using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Mapping;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What is asked about a list whose columns are not the ones the profile knows.</summary>
/// <param name="Version">The version of the profile that asks. An answer counts for this one only.</param>
/// <param name="Before">When the last list came that has gone out; nothing when there is none.</param>
/// <param name="Offers">The columns of this file, for whoever knows better.</param>
/// <param name="Given">What was answered before.</param>
/// <param name="Written">When the files of this list were written that are there and stay for now; nothing when there are none.</param>
/// <param name="MayGo">When nothing else speaks against it, the answer lets the list go out at once.</param>
public sealed record OpenQuestion(string FileName, string Supplier, int Version, DateTime? Before, IReadOnlyList<ColumnQuestion> Columns, IReadOnlyList<FoundColumn> Offers, IReadOnlyList<ColumnAnswer> Given, DateTime? Written, bool MayGo);

/// <summary>What somebody says about one column.</summary>
public sealed record TypedAnswer(string Column, AnswerKind Kind, string? NewColumn);

/// <summary>Asks which column it is now, and has the list calculated with the answer.</summary>
public sealed class QuestionService(AppDbContext db, RunInputs inputs, JobQueue jobs, LogWriter log)
{
    /// <summary>In how many versions before this one the names of columns are looked up.</summary>
    private const int EarlierVersions = 20;

    /// <summary>Whether there is something to answer: a question, or an answer that can still be changed because nothing has gone out with it.</summary>
    public static bool IsPossible(DeliveryState state, bool isAnswered) => state == DeliveryState.Question || (isAnswered && state is DeliveryState.Check or DeliveryState.Failed);

    /// <returns>Nothing when there is nothing to answer any more.</returns>
    /// <exception cref="NotFoundException">There is no such delivery.</exception>
    public async Task<OpenQuestion?> GetAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        var delivery = await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        return IsPossible(delivery.State, delivery.Answers.Count > 0) ? await OfAsync(delivery, cancel) : null;
    }

    /// <param name="version">The version of the profile that has asked, see <see cref="OpenQuestion.Version"/>.</param>
    /// <exception cref="ForbiddenException">Somebody wants the profile to learn who may not change profiles.</exception>
    /// <exception cref="RuleException">An answer is missing or not possible.</exception>
    /// <exception cref="ConflictException">Somebody else has answered, or the profile asks for something else by now.</exception>
    public async Task AnswerAsync(Person actor, long id, int version, IReadOnlyList<TypedAnswer> typed, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(typed);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var delivery = await db.Deliveries.FromSql($"""select *, xmin from "Delivery" where "Id" = {id} for update""").SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        await StillAllowed.DemandAsync(db, actor, Right.Deliver, cancel);
        if (typed.Any(answer => answer.Kind == AnswerKind.Always))
        {
            await StillAllowed.DemandAsync(db, actor, Right.EditProfiles, cancel);
        }

        if (delivery.State == DeliveryState.Calculating && IsSame(delivery.Answers, typed, actor))
        {
            return; // a second click
        }

        if (!IsPossible(delivery.State, delivery.Answers.Count > 0) || await OfAsync(delivery, cancel) is not { } question || question.Version != version)
        {
            throw new ConflictException();
        }

        var answers = question.Columns.Select((asked, place) => Read(asked, place, typed, question.Offers, actor)).ToList();
        (delivery.State, delivery.Reason, delivery.Answers) = (DeliveryState.Calculating, null, answers);
        jobs.AddRun(id, delivery.IsByHand ? RunOrder.ByHand(actor.Language) : RunOrder.Go(actor.Language, actor.Id));
        log.AddProfile(LogAction.QuestionAnswered, actor, id, delivery.ProfileId!.Value, EngineJson.Write(answers.Select(answer => answer with { By = null, ByName = null })), delivery.FileName);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(CancellationToken.None);
    }

    /// <summary>What is asked about a list, in short.</summary>
    public async Task<IReadOnlyList<ColumnQuestion>> OpenAsync(long id, CancellationToken cancel = default) =>
        await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel) is { } delivery && await OfAsync(delivery, cancel) is { } question ? question.Columns : [];

    /// <returns>Nothing when the profile is gone.</returns>
    private async Task<OpenQuestion?> OfAsync(Delivery delivery, CancellationToken cancel)
    {
        var version = await db.Versions.AsNoTracking().SingleOrDefaultAsync(x => db.Profiles.Any(profile => profile.Id == delivery.ProfileId && profile.CurrentVersionId == x.Id), cancel);
        if (version is null)
        {
            return null;
        }

        var prepared = await inputs.BuildAsync(version.Content, cancel);
        var now = delivery.ReadColumns ?? delivery.Found?.Columns ?? [];
        var last = await LastOutput.IdAsync(db, version.ProfileId, delivery.Id, cancel);
        var before = last is null ? null : await db.Deliveries.AsNoTracking().Where(x => x.WrittenRunId == last).Select(x => new { x.CreateDate, x.ReadColumns, x.Found }).SingleOrDefaultAsync(cancel);
        var content = version.Content with { Profile = prepared.Input.Profile };
        var questions = ColumnQuestion.Of(content, ColumnQuestion.Missing(content.Profile, now, prepared.Named), now, before?.ReadColumns ?? before?.Found?.Columns ?? [], prepared.Target.Fields, prepared.Target.Words, prepared.Named, await EarlierAsync(version, cancel));
        var isAsked = version.Content.AlwaysAsk || delivery.IsByHand || await db.Profiles.AnyAsync(x => x.Id == version.ProfileId && x.AskNext != null, cancel);
        var written = await db.Runs.Where(x => x.Id == delivery.WrittenRunId).Select(x => (DateTime?)x.EndedAt).SingleOrDefaultAsync(cancel);
        return new OpenQuestion(delivery.FileName, delivery.Supplier ?? "", version.Number, before?.CreateDate, questions, now, delivery.Answers, written, MayGo: written is null && before is not null && !isAsked);
    }

    /// <summary>The columns of the fields in the versions before, the newest first.</summary>
    private async Task<IReadOnlyList<FieldMapping>> EarlierAsync(ProfileVersion version, CancellationToken cancel)
    {
        var versions = await db.Versions.AsNoTracking().Where(x => x.ProfileId == version.ProfileId && x.Number < version.Number).OrderByDescending(x => x.Number).Take(EarlierVersions).ToListAsync(cancel);
        return [.. versions.SelectMany(one => one.Content.Profile.Fields).Where(mapping => mapping.Column is not null)];
    }

    private static ColumnAnswer Read(ColumnQuestion asked, int place, IReadOnlyList<TypedAnswer> typed, IReadOnlyList<FoundColumn> offers, Person actor)
    {
        var field = $"Answers[{place}]";
        var name = asked.Fields.Count > 0 ? string.Join(", ", asked.Fields) : asked.Column; // several may be asked, and the note above them stands alone
        var answer = typed.FirstOrDefault(one => one.Column == asked.Column) ?? throw new RuleException("Rule.AnswerMissing", field, name);
        if (answer.Kind == AnswerKind.Empty)
        {
            return asked.CanStayEmpty ? new ColumnAnswer(asked.Column, AnswerKind.Empty, null, actor.Id, actor.Name) : throw new RuleException("Rule.AnswerNeeded", field, name);
        }

        var column = offers.FirstOrDefault(offer => offer.Name == answer.NewColumn) ?? throw new RuleException("Rule.AnswerMissing", field, name);
        return new ColumnAnswer(asked.Column, answer.Kind, column.Name, actor.Id, actor.Name);
    }

    private static bool IsSame(IReadOnlyList<ColumnAnswer> given, IReadOnlyList<TypedAnswer> typed, Person actor) =>
        given.Count > 0 && given.All(answer => answer.By == actor.Id && typed.Contains(new TypedAnswer(answer.Column, answer.Kind, answer.NewColumn)));

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.Deliver);
    }
}
