using MatTransform.Core.Mail;

namespace MatTransform.Infrastructure.Mail;

/// <summary>For development: every mail becomes two files in a folder, as text and as it looks. The folder stands where the server does otherwise.</summary>
internal sealed class FolderTransport : IMailTransport
{
    public async Task SendAsync(MailServer server, Letter letter, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(letter);
        var path = Path.Combine(Directory.CreateDirectory(server.Host).FullName, letter.Id);
        await File.WriteAllTextAsync(path + ".txt", $"To: {letter.Name} <{letter.To}>\nSubject: {letter.Subject}\n\n{letter.Text}", cancel);
        await File.WriteAllTextAsync(path + ".html", letter.Html, cancel);
    }
}
