using MatTransform.Core.Accounts;
using MatTransform.Core.Jobs;
using MatTransform.Infrastructure.Housekeeping;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatTransform.Tests.Services.Data;

[Collection(DatabaseCollection.Name)]
public sealed class HousekeeperTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task What_nobody_can_use_any_more_goes_and_everything_else_stays()
    {
        var person = await app.AddPersonAsync("Old");
        var now = app.Clock.GetUtcNow().UtcDateTime;
        await app.WithDbAsync(async db =>
        {
            foreach (var (days, name) in new[] { (-8, "week"), (-1, "day"), (1, "good") })
            {
                var (end, hash) = (now.AddDays(days), System.Text.Encoding.UTF8.GetBytes(name));
                db.Sessions.Add(new AccountSession { AccountId = person.Id, TokenHash = hash, ExpiresAt = end });
                db.Links.Add(new AccountLink { AccountId = person.Id, TokenHash = hash, ExpiresAt = end });
                db.Invitations.Add(new Invitation { Email = name, EmailKey = name, TokenHash = hash, ExpiresAt = end });
                db.Jobs.Add(new Job { Kind = name, Lane = "failed", State = JobState.Failed, RunAt = end });
                db.Jobs.Add(new Job { Kind = name, Lane = "waiting", State = JobState.Waiting, RunAt = end });
            }

            return await db.SaveChangesAsync();
        });

        await Keeper().ClearAsync(CancellationToken.None);
        Assert.Equal(1, await app.WithDbAsync(db => db.Sessions.CountAsync()));
        Assert.Equal(1, await app.WithDbAsync(db => db.Links.CountAsync()));
        Assert.Equal(["day", "good"], await app.WithDbAsync(db => db.Invitations.OrderBy(x => x.Email).Select(x => x.Email).ToListAsync()));
        Assert.Equal(["day", "good"], await app.WithDbAsync(db => db.Jobs.Where(x => x.Lane == "failed").OrderBy(x => x.Kind).Select(x => x.Kind).ToListAsync()));
        Assert.Equal(3, await app.WithDbAsync(db => db.Jobs.CountAsync(x => x.Lane == "waiting")));
    }

    private Housekeeper Keeper() => new(app.Scopes, app.Clock, NullLogger<Housekeeper>.Instance);
}
