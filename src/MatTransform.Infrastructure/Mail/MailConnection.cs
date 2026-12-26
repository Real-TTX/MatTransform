using System.Text.Json;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Jobs;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Mail;

/// <summary>The mail server: from the variables of the installation, else the one an administrator has connected. Only one that has taken a mail is saved.</summary>
public sealed class MailConnection(AppDbContext db, FixedSettings variables, IMailTransport transport, Vault vault, JobQueue jobs, LogWriter log)
{
    /// <summary>Mails that were tried and could not leave. What only one address was to blame for is not among them.</summary>
    private IQueryable<Job> Stuck => db.Jobs.Where(x => x.Kind == MailHandler.Name && x.State != JobState.Running && x.Error != null && x.Error != nameof(MailTrouble.Recipient));

    public async Task<MailView> GetAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        var server = await FindAsync(cancel);
        return new MailView(server is null ? null : server with { Password = null }, !string.IsNullOrEmpty(server?.Password), variables.Mail is not null, await Stuck.CountAsync(cancel));
    }

    /// <summary>Connects the server, or another one: a mail to the own address goes out first, and only then it is saved.</summary>
    /// <exception cref="RuleException">Something is missing, or the mail did not get out.</exception>
    public async Task SaveAsync(Person actor, MailInput input, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(input);
        if (variables.Mail is not null)
        {
            throw new ForbiddenException();
        }

        var server = Read(input, await FindAsync(cancel));
        await SendTestAsync(actor, server, cancel);
        var setting = await db.Settings.SingleAsync(cancel);
        setting.Mail = JsonSerializer.Serialize(server with { Password = server.Password is null ? null : vault.Close(server.Password, Vault.Mail) });
        log.Add(LogAction.MailConnected, Severity.Info, actor, server.Host);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await db.SaveAsync(cancel);
        await FreeStuckAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>Sends a mail to the own address through the server that is connected.</summary>
    /// <exception cref="RuleException">It did not get out.</exception>
    public async Task TryAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        await SendTestAsync(actor, await FindAsync(cancel) ?? throw new NotFoundException(), cancel);
        await FreeStuckAsync(cancel);
    }

    /// <summary>From now on there is no mail. What still waits is dropped.</summary>
    public async Task DisconnectAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var setting = await db.Settings.SingleAsync(cancel);
        if (setting.Mail is not null)
        {
            setting.Mail = null;
            log.Add(LogAction.MailDisconnected, Severity.Info, actor);
            await db.SaveAsync(cancel);
            await db.Jobs.Where(x => x.Kind == MailHandler.Name && x.State != JobState.Running).ExecuteDeleteAsync(cancel);
            await work.CommitAsync(CancellationToken.None);
        }
    }

    internal async Task<MailServer?> FindAsync(CancellationToken cancel)
    {
        if (variables.Mail is not null)
        {
            return variables.Mail;
        }

        return await db.Settings.Select(x => x.Mail).SingleAsync(cancel) is { } stored && JsonSerializer.Deserialize<MailServer>(stored) is { } server
            ? server with { Password = vault.Open(server.Password, Vault.Mail) }
            : null;
    }

    private static MailServer Read(MailInput input, MailServer? before)
    {
        var host = input.Host?.Trim() ?? "";
        if (host.Length > Limits.MailHost || Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new RuleException("Rule.MailHost", "Host");
        }

        var port = input.Port is > 0 and < 65536 ? input.Port.Value : throw new RuleException("Rule.MailPort", "Port");
        var user = string.IsNullOrWhiteSpace(input.User) ? null : input.User.Trim();
        if (user?.Length > Limits.MailUser)
        {
            throw new RuleException("Rule.TooLong", "UserName", Limits.MailUser);
        }

        var password = user is null ? null : string.IsNullOrEmpty(input.Password) ? before?.Password : input.Password;
        if (user is not null && (string.IsNullOrEmpty(password) || (string.IsNullOrEmpty(input.Password) && (before!.Host, before.Port, before.User) != (host, port, user))))
        {
            throw new RuleException("Rule.MailPassword", "Password"); // the stored one goes to no other server: whoever runs that would get to know it
        }

        return new MailServer(host, port, user, password, EmailAddress.Read(input.From, "From"));
    }

    private async Task SendTestAsync(Person actor, MailServer server, CancellationToken cancel)
    {
        try
        {
            var note = new MailNote(MailKind.Test, actor.Email, actor.Name, actor.Language, null, null, []);
            await transport.SendAsync(server, LetterWriter.Write("test-" + Guid.NewGuid().ToString("N"), note), cancel);
        }
        catch (MailException ex)
        {
            throw new RuleException("MailTrouble." + ex.Trouble, ex.Trouble switch
            {
                MailTrouble.Server or MailTrouble.Certificate or MailTrouble.Open => "Host",
                MailTrouble.SignIn => "Password",
                MailTrouble.Sender => "From",
                _ => null,
            });
        }
    }

    /// <summary>The server works: what is stuck goes out now.</summary>
    private async Task FreeStuckAsync(CancellationToken cancel)
    {
        await Stuck.ExecuteUpdateAsync(set => set.SetProperty(x => x.State, JobState.Waiting).SetProperty(x => x.Attempt, 0).SetProperty(x => x.Error, (string?)null)
            .SetProperty(x => x.RunAt, x => x.CreateDate), cancel);
        jobs.WakeUp(MailHandler.Name);
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Manage);
    }
}
