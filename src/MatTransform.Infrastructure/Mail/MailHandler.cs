using MatTransform.Core.Accounts;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Settings;

namespace MatTransform.Infrastructure.Mail;

/// <summary>Sends the mails that wait.</summary>
internal sealed class MailHandler(MailConnection connection, IMailTransport transport, Vault vault, LogWriter log, TimeProvider clock) : IJobHandler
{
    public const string Name = "mail";

    /// <summary>For these reasons a mail waits: it is tried again, and goes out at once when the connection is better. In all other cases that would not help.</summary>
    internal static readonly IReadOnlyList<string> Curable =
    [
        nameof(MailTrouble.Server), nameof(MailTrouble.Certificate), nameof(MailTrouble.Open), nameof(MailTrouble.SignIn), nameof(MailTrouble.Sender), nameof(MailTrouble.Refused),
    ];

    private const int Tries = 10;
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan[] Pauses = [TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)];

    public string Kind => Name;

    public string Lane => Name;

    public async Task RunAsync(Job job, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(job);
        var note = MailNote.Open(vault, job.Payload) ?? throw new MailException(MailTrouble.Unreadable);
        if (note.Until < clock.GetUtcNow().UtcDateTime)
        {
            throw new MailException(MailTrouble.Late);
        }

        var server = await connection.FindAsync(cancel) ?? throw new MailException(MailTrouble.Off);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Limit); // one server that hangs must not hold up the other mails for long
        await transport.SendAsync(server, LetterWriter.Write($"{job.Id}-{job.CreateDate:yyyyMMddHHmmss}", note), limit.Token);
    }

    public Task<TimeSpan?> FailAsync(Job job, Exception error)
    {
        ArgumentNullException.ThrowIfNull(job);
        var (before, trouble) = (job.Error, (error as MailException)?.Trouble ?? MailTrouble.Server);
        job.Error = trouble.ToString();
        if (Curable.Contains(job.Error) && job.Attempt < Tries)
        {
            return Task.FromResult<TimeSpan?>(Pauses[Math.Clamp(job.Attempt - 1, 0, Pauses.Length - 1)]);
        }

        var reason = trouble == MailTrouble.Late && before is not null ? before : job.Error; // why it had to wait says more than that it did
        log.Add(LogAction.MailFailed, Severity.Error, null, MailNote.RecipientOf(vault, job.Payload), reason);
        return Task.FromResult<TimeSpan?>(null);
    }
}
