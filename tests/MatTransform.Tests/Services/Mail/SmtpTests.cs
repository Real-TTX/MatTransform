using System.Net;
using System.Net.Sockets;
using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Mail;

namespace MatTransform.Tests.Services.Mail;

/// <summary>The real transport against a server that says what the test wants.</summary>
public sealed class SmtpTests
{
    private static readonly Letter Letter = new("7-1", "ada@example.com", "Ada", "Grüße", "Text", "<p>Text</p>");

    [Fact]
    public async Task A_mail_reaches_the_server()
    {
        using var server = new SmtpServer();
        await SendAsync(server);
        var mail = await server.Mail;
        Assert.Contains("To: Ada <ada@example.com>", mail, StringComparison.Ordinal);
        Assert.Contains("From: MatTransform <prices@example.com>", mail, StringComparison.Ordinal);
        Assert.Contains("Message-Id: <7-1@example.com>", mail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Auto-Submitted: auto-generated", mail, StringComparison.Ordinal);
        Assert.Contains("text/plain", mail, StringComparison.Ordinal);
        Assert.Contains("text/html", mail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MAIL", "553 not you", MailTrouble.Sender)]
    [InlineData("RCPT", "550 nobody here", MailTrouble.Recipient)]
    [InlineData("RCPT", "451 come back later", MailTrouble.Refused)] // the address may be fine
    [InlineData("DATA", "554 no", MailTrouble.Refused)]
    [InlineData("EHLO", "", MailTrouble.Server)] // hangs up
    public async Task It_says_in_one_word_what_is_wrong(string command, string answer, MailTrouble trouble)
    {
        using var server = new SmtpServer((command, answer));
        var refused = await Assert.ThrowsAsync<MailException>(() => SendAsync(server));
        Assert.Equal((trouble, answer.Length == 0 ? trouble.ToString() : $"{trouble} {answer[..3]}"), (refused.Trouble, refused.Message)); // the server may repeat the address, and the message goes into the log of the program
    }

    [Fact]
    public async Task A_password_the_server_does_not_take_is_said_as_well()
    {
        using var server = new SmtpServer(("AUTH", "535 wrong"));
        Assert.Equal(MailTrouble.SignIn, (await Assert.ThrowsAsync<MailException>(() => SendAsync(server, "post"))).Trouble);
        using var without = new SmtpServer();
        await SendAsync(without, "post"); // the server stands next to us, so it may do without encryption
    }

    [Fact]
    public async Task Where_nobody_listens_there_is_no_server()
    {
        int port;
        using (var server = new SmtpServer())
        {
            port = server.Port;
        }

        var nobody = new MailServer("127.0.0.1", port, null, null, "prices@example.com");
        Assert.Equal(MailTrouble.Server, (await Assert.ThrowsAsync<MailException>(() => new SmtpTransport().SendAsync(nobody, Letter, CancellationToken.None))).Trouble);
    }

    [Fact]
    public async Task A_server_that_does_not_encrypt_is_not_taken_when_encryption_is_asked_for()
    {
        using var server = new SmtpServer();
        var strict = new MailServer("127.0.0.1", server.Port, null, null, "prices@example.com", MailSecurity.StartTls);
        Assert.Equal(MailTrouble.Open, (await Assert.ThrowsAsync<MailException>(() => new SmtpTransport().SendAsync(strict, Letter, CancellationToken.None))).Trouble);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.7.7", true)]
    [InlineData("::ffff:192.168.7.7", true)]
    [InlineData("203.0.113.9", false)]
    [InlineData("::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("2001:db8::1", false)]
    public void Only_the_own_network_may_do_without_encryption(string address, bool near) => Assert.Equal(near, SmtpTransport.IsPrivate(IPAddress.Parse(address)));

    private static Task SendAsync(SmtpServer server, string? user = null) =>
        new SmtpTransport().SendAsync(new MailServer("127.0.0.1", server.Port, user, "secret", "prices@example.com"), Letter, CancellationToken.None);

    /// <summary>Speaks as much SMTP as a mail needs, with one client. To one command it gives the answer of the test; an empty one hangs up.</summary>
    private sealed class SmtpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public SmtpServer(params (string Command, string Answer)[] answers)
        {
            _listener.Start();
            Mail = ServeAsync(answers.ToDictionary(answer => answer.Command, answer => answer.Answer, StringComparer.Ordinal));
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>What has arrived, once the client has said goodbye.</summary>
        public Task<string> Mail { get; }

        public void Dispose() => _listener.Dispose();

        private async Task<string> ServeAsync(Dictionary<string, string> answers)
        {
            using var client = await _listener.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream());
            await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\r\n" };
            await writer.WriteLineAsync("220 ready");
            var mail = "";
            while (await reader.ReadLineAsync() is { } line)
            {
                var command = line.Split(' ')[0].ToUpperInvariant();
                var answer = answers.GetValueOrDefault(command) ?? command switch { "EHLO" => "250-here\r\n250 AUTH PLAIN", "AUTH" => "235 fine", "DATA" => "354 go", "QUIT" => "221 bye", _ => "250 fine" };
                if (answer.Length == 0)
                {
                    break;
                }

                await writer.WriteLineAsync(answer);
                if (command == "DATA" && answer.StartsWith('3'))
                {
                    while (await reader.ReadLineAsync() is { } text && text != ".")
                    {
                        mail += text + "\n";
                    }

                    await writer.WriteLineAsync("250 taken");
                }
            }

            return mail;
        }
    }
}
