using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Infrastructure.Data;

namespace MatTransform.Infrastructure.Log;

/// <summary>Writes into the log, in the same transaction as the change: both happen or neither does. The caller saves.</summary>
public sealed class LogWriter(AppDbContext db, TimeProvider clock)
{
    /// <param name="actor">Who has done it; nobody when MatTransform does it by itself.</param>
    /// <param name="values">What goes into the places of the sentence <c>Log.&lt;action&gt;</c>.</param>
    internal void Add(LogAction action, Severity level, Person? actor, params string[] values) => Add(action, level, actor?.Id, actor?.Name, actor?.Email, values);

    /// <summary>The same for a line that also stands in the history of a delivery.</summary>
    internal void Add(LogAction action, Severity level, Person? actor, long delivery, params string[] values) => Add(action, level, actor?.Id, actor?.Name, actor?.Email, values, delivery);

    /// <summary>The same for a line about the profile that the delivery is calculated with. A job does it, for whoever has asked for it.</summary>
    internal void AddCalculated(LogAction action, Account? actor, Delivery delivery, SupplierProfile profile, params string[] values) => Add(action, Severity.Info, actor?.Id, actor?.Name, actor?.Email, values, delivery.Id, profile.Id);

    /// <summary>For a profile that somebody has saved or chosen.</summary>
    /// <param name="actor">Nobody when MatTransform has recognised it.</param>
    internal void AddProfile(LogAction action, Person? actor, long? delivery, long profile, params string[] values) => Add(action, Severity.Info, actor?.Id, actor?.Name, actor?.Email, values, delivery, profile);

    /// <summary>For somebody who is not signed in at this moment, but does it with the own account. That is stored already.</summary>
    internal void AddOwn(LogAction action, Severity level, Account actor, params string[] values) => Add(action, level, actor.Id, actor.Name, actor.Email, values);

    private void Add(LogAction action, Severity level, long? account, string? name, string? email, string[] values, long? delivery = null, long? profile = null) => db.Log.Add(new LogEntry
    {
        CreateDate = clock.GetUtcNow().UtcDateTime,
        Level = level,
        Action = action,
        Values = values,
        AccountId = account,
        ActorName = name,
        ActorEmail = email,
        DeliveryId = delivery,
        ProfileId = profile,
    });
}
