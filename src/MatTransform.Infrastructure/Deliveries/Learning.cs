using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Profiles;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>
/// "From now on always": what somebody has said about a missing column becomes a version of the profile and a word of the dictionary, but only when the files have gone out with it, and in the same
/// transaction. Until then a wrong answer has changed nothing.
/// </summary>
internal sealed class Learning(AppDbContext db, RunInputs inputs, VersionWriter versions, LogWriter log)
{
    /// <param name="profile">Held for update by the caller, and so is the delivery.</param>
    /// <returns>What the profile does from now on.</returns>
    public async Task<ProfileContent> LearnAsync(Delivery delivery, SupplierProfile profile, CancellationToken cancel)
    {
        var current = await db.Versions.AsNoTracking().SingleAsync(x => x.Id == profile.CurrentVersionId, cancel);
        var answers = delivery.Answers.Where(answer => answer is { Kind: AnswerKind.Always, NewColumn: not null }).ToList();
        if (answers.Count == 0)
        {
            return current.Content;
        }

        // the answer may be days old, and the person may not change profiles any more; then it was good for this file only
        var ids = answers.Select(answer => answer.By).ToList();
        var people = (await db.Accounts.AsNoTracking().Where(x => ids.Contains(x.Id) && !x.Disabled).ToListAsync(cancel)).Where(account => account.Role.Has(Right.EditProfiles)).ToDictionary(account => account.Id);
        var learned = answers.Where(answer => answer.By is { } by && people.ContainsKey(by)).ToList();
        var prepared = await inputs.BuildAsync(current.Content, cancel);
        var content = ColumnAnswers.Apply(current.Content, learned, prepared.Named);
        if (VersionDiff.Between(current.Content, content).Count == 0)
        {
            return current.Content;
        }

        var person = Person.Of(people[learned[^1].By!.Value]);
        await versions.AddAsync(person, profile, content, VersionTitle.Answered(learned), current.Number + 1, delivery.Id, cancel);
        await AddWordsAsync(person, profile, delivery.Id, current.Content, learned, cancel);
        return content;
    }

    /// <summary>The next supplier with a column of this name gets it proposed.</summary>
    private async Task AddWordsAsync(Person person, SupplierProfile profile, long delivery, ProfileContent before, IReadOnlyList<ColumnAnswer> learned, CancellationToken cancel)
    {
        var target = await db.Targets.FromSql($"""select * from "Target" where "Id" = {profile.TargetId} for update""").SingleAsync(cancel);
        foreach (var answer in learned)
        {
            var field = before.Profile.Fields.Where(mapping => string.Equals(mapping.Column, answer.Column, StringComparison.OrdinalIgnoreCase)).Select(mapping => target.Fields.Find(mapping.FieldId)).FirstOrDefault(row => row is not null)?.Field;
            if (field is not null && target.Words.Learn(answer.NewColumn!, field.Id, profile.Name, delivery) is { } words)
            {
                target.Words = words;
                log.Add(LogAction.WordAdded, Severity.Info, person, target.Name, answer.NewColumn!, field.Name);
            }
        }
    }
}
