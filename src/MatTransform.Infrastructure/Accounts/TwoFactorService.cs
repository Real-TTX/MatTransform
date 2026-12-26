using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>How the second factor of an account stands.</summary>
/// <param name="CodesLeft">Recovery codes nobody has used yet.</param>
/// <param name="NeedsPassword">The password was typed too long ago for a change.</param>
public sealed record TwoFactorView(bool On, int CodesLeft, bool NeedsPassword);

/// <summary>A key that waits for its first code.</summary>
/// <param name="Address">What the app reads from the picture.</param>
public sealed record TwoFactorSetup(string Key, string Address);

/// <summary>The second step of the sign-in: a code from an authenticator app, or one of the recovery codes when the phone is gone.</summary>
public sealed class TwoFactorService(AppDbContext db, PasswordGate gate, SessionService sessions, Vault vault, MailQueue mails, LogWriter log, TimeProvider clock)
{
    private static readonly TimeSpan SetupTime = TimeSpan.FromMinutes(15);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<TwoFactorView> GetAsync(Session session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var on = await db.Accounts.AnyAsync(x => x.Id == session.Person.Id && x.TwoFactorAt != null, cancel);
        return new TwoFactorView(on, on ? await db.RecoveryCodes.CountAsync(x => x.AccountId == session.Person.Id && x.UsedAt == null, cancel) : 0, !await gate.IsFreshAsync(session, cancel));
    }

    /// <summary>Makes a key. It counts only when a code has proved that the app has it.</summary>
    public Task BeginAsync(Session session, string? password, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return gate.ChangeAsync(session, password, "Password", account =>
        {
            Demand(account.TwoFactorAt is null);
            var until = (Now + SetupTime).Ticks.ToString(CultureInfo.InvariantCulture);
            account.TwoFactorSecret = vault.Close($"{until}:{Totp.NewKey()}", Vault.TwoFactor, WaitingFor(session));
            return Task.CompletedTask;
        }, cancel);
    }

    /// <summary>The key that waits. Only the session that has asked for it sees it, and not for long.</summary>
    public async Task<TwoFactorSetup?> SetupAsync(Session session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var closed = await db.Accounts.Where(x => x.Id == session.Person.Id && x.TwoFactorAt == null).Select(x => x.TwoFactorSecret).SingleOrDefaultAsync(cancel);
        return WaitingKey(session, closed) is { } key ? new TwoFactorSetup(key, Totp.AddressOf(key, session.Person.Email)) : null;
    }

    /// <summary>Turns the second factor on with the first code and signs out everywhere else.</summary>
    /// <returns>The recovery codes. Nobody can read them again later.</returns>
    /// <exception cref="RuleException">The code is wrong, or the key no longer waits: it took too long, or another device has begun anew.</exception>
    public async Task<IReadOnlyList<string>> FinishAsync(Session session, string? code, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var tries = await gate.HoldTriesAsync(session.Person.Id, cancel);
        var account = await gate.HoldAsync(session.Person.Id, cancel) ?? throw new NotFoundException();
        Demand(account.TwoFactorAt is null);
        var key = WaitingKey(session, account.TwoFactorSecret) ?? throw new RuleException("Rule.KeyOver", null);
        tries!.TwoFactorStep = Totp.Check(key, Digits(code), 0, Now) ?? throw new RuleException("Rule.CodeWrong", "Code");
        (account.TwoFactorSecret, account.TwoFactorAt) = (vault.Close(key, Vault.TwoFactor), Now);
        var codes = await NewCodesAsync(account.Id, cancel);
        await sessions.EndOthersAsync(session, cancel);
        log.Add(LogAction.TwoFactorOn, Severity.Info, session.Person);
        await db.SaveAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
        return codes;
    }

    /// <summary>New recovery codes; the ones from before no longer work.</summary>
    public async Task<IReadOnlyList<string>> RenewCodesAsync(Session session, string? password, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        IReadOnlyList<string> codes = [];
        await gate.ChangeAsync(session, password, "Password", async account =>
        {
            Demand(account.TwoFactorAt is not null);
            codes = await NewCodesAsync(account.Id, cancel);
            log.Add(LogAction.RecoveryCodesMade, Severity.Info, session.Person);
        }, cancel);
        return codes;
    }

    /// <summary>Turns it off and signs out everywhere else.</summary>
    public Task TurnOffAsync(Session session, string? password, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        return gate.ChangeAsync(session, password, "Password", async account =>
        {
            Demand(account.TwoFactorAt is not null);
            await RemoveAsync(account, cancel);
            await sessions.EndOthersAsync(session, cancel);
            log.Add(LogAction.TwoFactorOff, Severity.Info, session.Person);
        }, cancel);
    }

    /// <summary>The second step of the sign-in.</summary>
    /// <returns>The token of the session; nothing when the first step is no longer worth anything.</returns>
    /// <exception cref="RuleException">The code is wrong, or there were too many tries.</exception>
    public async Task<string?> SignInAsync(HalfSession half, string? code, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(half);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var tries = await gate.HoldTriesAsync(half.AccountId, cancel);
        var account = await gate.HoldAsync(half.AccountId, cancel);
        if (tries is null || account is not { Disabled: false, TwoFactorAt: not null })
        {
            return null;
        }

        if (tries.CodesLockedUntil > Now)
        {
            throw new RuleException("Rule.Wait", "Code");
        }

        if (!await FitsAsync(account, tries, code ?? "", cancel))
        {
            tries.FailedCodes++;
            tries.CodesLockedUntil = PasswordGate.WaitAfter(tries.FailedCodes) is { } wait ? Now + wait : null;
            if (tries.CodesLockedUntil is not null)
            {
                log.Add(LogAction.CodesLocked, Severity.Warning, null, account.Email);
            }

            await db.SaveChangesAsync(CancellationToken.None);
            await work.CommitAsync(CancellationToken.None);
            throw new RuleException("Rule.CodeWrong", "Code");
        }

        (tries.FailedCodes, tries.CodesLockedUntil) = (0, null);
        var token = await sessions.CompleteAsync(half);
        if (token is not null)
        {
            await db.SaveChangesAsync(CancellationToken.None);
            await work.CommitAsync(CancellationToken.None);
        }

        return token;
    }

    /// <summary>Takes the second factor away from the account, whose row is held, and tells its owner. The caller saves.</summary>
    internal async Task RemoveAsync(Account account, CancellationToken cancel)
    {
        (account.TwoFactorSecret, account.TwoFactorAt) = (null, null);
        await db.RecoveryCodes.Where(x => x.AccountId == account.Id).ExecuteDeleteAsync(cancel);
        await mails.AddNoteAsync(MailKind.TwoFactorOff, new Recipient(account.Email, account.Name, account.Language), cancel);
    }

    private async Task<bool> FitsAsync(Account account, AccountTries tries, string code, CancellationToken cancel)
    {
        if (Digits(code) is { Length: 6 } digits && vault.Open(account.TwoFactorSecret, Vault.TwoFactor) is { } key && Totp.Check(key, digits, tries.TwoFactorStep, Now) is { } step)
        {
            tries.TwoFactorStep = step;
            return true;
        }

        var hash = Secrets.HashOfCode(code);
        if (await db.RecoveryCodes.FirstOrDefaultAsync(x => x.AccountId == account.Id && x.CodeHash == hash && x.UsedAt == null, cancel) is not { } spare)
        {
            return false;
        }

        spare.UsedAt = Now;
        log.AddOwn(LogAction.RecoveryCodeUsed, Severity.Warning, account);
        return true;
    }

    private async Task<IReadOnlyList<string>> NewCodesAsync(long account, CancellationToken cancel)
    {
        await db.RecoveryCodes.Where(x => x.AccountId == account).ExecuteDeleteAsync(cancel);
        var codes = Enumerable.Range(0, Limits.RecoveryCodes).Select(_ => Secrets.NewCode()).ToList();
        db.RecoveryCodes.AddRange(codes.Select(code => new RecoveryCode { AccountId = account, CodeHash = Secrets.HashOfCode(code) }));
        return codes;
    }

    private string? WaitingKey(Session session, string? closed) =>
        vault.Open(closed, Vault.TwoFactor, WaitingFor(session))?.Split(':') is [var until, var key] && new DateTime(long.Parse(until, CultureInfo.InvariantCulture), DateTimeKind.Utc) > Now ? key : null;

    private static string WaitingFor(Session session) => "waiting:" + session.Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>People also type 123 456.</summary>
    private static string Digits(string? code) => string.Concat((code ?? "").Where(c => !char.IsWhiteSpace(c)));

    /// <summary>The page was open in two windows, and the other one was faster.</summary>
    private static void Demand(bool stands)
    {
        if (!stands)
        {
            throw new ConflictException();
        }
    }
}
