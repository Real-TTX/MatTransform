using System.Net;
using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MatTransform.Core;
using MatTransform.Core.Mail;
using MimeKit;
using MimeKit.Text;

namespace MatTransform.Infrastructure.Mail;

/// <summary>Sends through a mail server and says in one word what is wrong when it does not work.</summary>
internal sealed class SmtpTransport : IMailTransport
{
    private const int TlsPort = 465;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    public async Task SendAsync(MailServer server, Letter letter, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(letter);
        using var message = Write(server, letter);

        // name and issuer of the certificate are checked. Whether it was called back is not: where the list of those cannot be reached, not a single mail would get out.
        using var client = new SmtpClient { Timeout = (int)Patience.TotalMilliseconds, CheckCertificateRevocation = false };
        var connected = false;
        try
        {
            await client.ConnectAsync(server.Host, server.Port, OptionsOf(server), cancel);
            connected = true;
            if (server.User is not null)
            {
                if (!client.IsSecure && server.Security == MailSecurity.Auto && !await IsNearAsync(server.Host, cancel))
                {
                    throw new MailException(MailTrouble.Open);
                }

                await client.AuthenticateAsync(server.User, server.Password ?? "", cancel);
            }

            await client.SendAsync(message, cancel);
            await client.DisconnectAsync(true, cancel);
        }
        catch (Exception ex) when (TroubleOf(ex, connected) is { } trouble)
        {
            throw new MailException(trouble, (int?)(ex as SmtpCommandException)?.StatusCode, ex);
        }
    }

    private static MimeMessage Write(MailServer server, Letter letter)
    {
        var message = new MimeMessage
        {
            Subject = letter.Subject,
            MessageId = $"{letter.Id}@{server.From.Split('@')[^1]}",
            Body = new MultipartAlternative { new TextPart(TextFormat.Plain) { Text = letter.Text }, new TextPart(TextFormat.Html) { Text = letter.Html } },
        };
        message.From.Add(new MailboxAddress("MatTransform", server.From));
        message.To.Add(new MailboxAddress(letter.Name, letter.To));
        message.Headers.Add(HeaderId.AutoSubmitted, "auto-generated"); // so that nobody's note about a holiday answers it
        return message;
    }

    private static SecureSocketOptions OptionsOf(MailServer server) => server.Security switch
    {
        MailSecurity.None => SecureSocketOptions.None,
        MailSecurity.StartTls => SecureSocketOptions.StartTls,
        MailSecurity.Tls => SecureSocketOptions.SslOnConnect,
        _ => server.Port == TlsPort ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable,
    };

    /// <summary>A server of the own network may do without encryption. Through the internet the password would lie open, and somebody on the way could switch the encryption off.</summary>
    private static async Task<bool> IsNearAsync(string host, CancellationToken cancel) => (await Dns.GetHostAddressesAsync(host, cancel)).All(IsPrivate);

    internal static bool IsPrivate(IPAddress address)
    {
        address = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(address) || address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return IPAddress.IsLoopback(address) || address.IsIPv6UniqueLocal || address.IsIPv6LinkLocal;
        }

        var part = address.GetAddressBytes();
        return part[0] == 10 || (part[0] == 172 && part[1] is >= 16 and < 32) || (part[0] == 192 && part[1] == 168);
    }

    private static MailTrouble? TroubleOf(Exception ex, bool connected) => ex switch
    {
        SslHandshakeException => MailTrouble.Certificate,
        AuthenticationException => MailTrouble.SignIn,
        NotSupportedException => connected ? MailTrouble.SignIn : MailTrouble.Open, // the server knows no sign-in, or no encryption
        SmtpCommandException { ErrorCode: SmtpErrorCode.SenderNotAccepted } => MailTrouble.Sender,
        SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted, StatusCode: >= (SmtpStatusCode)500 } => MailTrouble.Recipient,
        SmtpCommandException => MailTrouble.Refused,
        SocketException or IOException or TimeoutException or ProtocolException => MailTrouble.Server,
        _ => null,
    };
}
