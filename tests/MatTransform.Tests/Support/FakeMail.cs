using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Mail;

namespace MatTransform.Tests.Support;

/// <summary>Takes the mails instead of a server.</summary>
internal sealed partial class FakeMail : IMailTransport
{
    private readonly ConcurrentQueue<Letter> _sent = new();

    /// <summary>What is wrong with the server at the moment.</summary>
    public MailTrouble? Trouble { get; set; }

    /// <summary>The server the last mail was given to.</summary>
    public MailServer? Last { get; private set; }

    public Task SendAsync(MailServer server, Letter letter, CancellationToken cancel)
    {
        Last = server;
        if (Trouble is { } trouble)
        {
            throw new MailException(trouble, "550 not now");
        }

        _sent.Enqueue(letter);
        return Task.CompletedTask;
    }

    /// <summary>In the order in which they got out.</summary>
    public IReadOnlyList<Letter> All => [.. _sent];

    public IReadOnlyList<Letter> To(string address) => [.. _sent.Where(letter => letter.To == address)];

    /// <summary>The path of the link in a mail that has to begin with this address.</summary>
    public static string PathIn(Letter letter, string home)
    {
        var link = new Uri(Link().Match(letter.Text).Value);
        Assert.Equal(home, link.GetLeftPart(UriPartial.Authority));
        Assert.Contains($"href=\"{link.OriginalString}\"", letter.Html, StringComparison.Ordinal);
        return link.PathAndQuery;
    }

    [GeneratedRegex("https?://\\S+")]
    private static partial Regex Link();
}
