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

    private const int Tries = 10;
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan[] Pauses = [TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)];

    public string Kind => Name;

    public string Lane => Name;

    public async Task RunAsync(Job job, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (MailNote.Open(vault, job.Payload) is not { } note || note.Until < clock.GetUtcNow().UtcDateTime || await connection.FindAsync(cancel) is not { } server)
        {
            return; // nobody can read it any more, its link is too old, or mail was switched off
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Limit); // one server that hangs must not hold up the other mails for long
        await transport.SendAsync(server, LetterWriter.Write($"{job.Id}-{job.CreateDate:yyyyMMddHHmmss}", note), limit.Token);
    }

    public Task<TimeSpan?> FailAsync(Job job, Exception error)
    {
        ArgumentNullException.ThrowIfNull(job);
        var trouble = (error as MailException)?.Trouble ?? MailTrouble.Server;
        job.Error = trouble.ToString();
        if (trouble != MailTrouble.Recipient && job.Attempt < Tries)
        {
            return Task.FromResult<TimeSpan?>(Pauses[Math.Clamp(job.Attempt - 1, 0, Pauses.Length - 1)]);
        }

        log.Add(LogAction.MailFailed, Severity.Error, null, MailNote.Open(vault, job.Payload)?.To ?? "–", job.Error);
        return Task.FromResult<TimeSpan?>(null);
    }
}
