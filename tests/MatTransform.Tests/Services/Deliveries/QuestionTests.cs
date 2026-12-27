using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Deliveries;

/// <summary>A column has another name all of a sudden: it is asked for once, and what somebody says counts for this list or for ever.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class QuestionTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly TypedAnswer Always = new("price", AnswerKind.Always, "price net"), Once = Always with { Kind = AnswerKind.Once };

    [DbFact]
    public async Task An_answer_for_ever_makes_a_version_and_a_word_and_the_next_list_asks_nothing()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        Assert.Equal((DeliveryState.Question, null), (second.State, second.WrittenRunId));
        var question = (await AskedAsync(known, second.Id))!;
        var column = Assert.Single(question.Columns);
        Assert.Equal(("price", "price net", false, 1), (column.Column, column.Candidate, column.CanStayEmpty, question.Version));
        Assert.Equal(1, await known.VersionAsync()); // nobody has said anything yet

        await known.AnswerAsync(second.Id, Always);
        Assert.Equal(1, await known.VersionAsync()); // and it only counts when the list has gone out
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Done, after.RunId), (after.State, after.WrittenRunId));
        Assert.Contains(Known.Price(1), await known.TextAsync(second.Id), StringComparison.Ordinal);
        Assert.Equal(2, await known.VersionAsync());
        var version = await app.WithDbAsync(db => db.Versions.SingleAsync(x => x.ProfileId == known.Profile && x.Number == 2));
        Assert.Equal(("„price net“ statt „price“", known.Person.Id), (version.Title.Text("de"), version.AccountId));
        Assert.Contains("price net", (await app.WithDbAsync(db => db.Targets.SingleAsync(x => x.Key == known.Target))).Words.Rows.Select(row => row.Word?.Word));

        var third = await known.SendAsync(Renamed(known, 42));
        Assert.Equal((DeliveryState.Done, 2), (third.State, (await known.RunAsync(third.Id)).VersionNumber));
        Assert.Equal(DeliveryState.Question, (await known.SendAsync()).State); // the old name is the unknown one now
    }

    [DbFact]
    public async Task An_answer_for_one_list_changes_nothing_else()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await known.AnswerAsync(second.Id, Once);
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Done, 1), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));
        Assert.DoesNotContain("price net", (await app.WithDbAsync(db => db.Targets.SingleAsync(x => x.Key == known.Target))).Words.Rows.Select(row => row.Word?.Word));
        Assert.Equal(DeliveryState.Question, (await known.SendAsync(Renamed(known))).State);
    }

    /// <summary>The answer is right and nothing else is odd, but the files of the last time are there.</summary>
    [DbFact]
    public async Task An_answer_does_not_replace_what_has_gone_out()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync();
        await known.AnswerAsync((await known.SendAsync(Renamed(known))).Id, Always);
        await app.WorkAsync("files");
        await app.OrdersAsync(orders => orders.CalculateAgainAsync(known.Person, second.Id, second.RunId!.Value));
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Question, (await app.DeliveryAsync(second.Id)).State); // now it is the old name that is missing
        await known.AnswerAsync(second.Id, new TypedAnswer("price net", AnswerKind.Once, "price"));
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Check, second.WrittenRunId), (after.State, after.WrittenRunId));
        Assert.Equal(CheckCode.Recalculated, Assert.Single((await known.RunAsync(second.Id)).Reasons).Code);
    }

    [DbFact]
    public async Task An_answer_for_an_older_version_of_the_profile_does_not_count()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new TidySpaces(), out _));
        Assert.Equal((DeliveryState.Question, 2), ((await app.DeliveryAsync(second.Id)).State, (await AskedAsync(known, second.Id))!.Version));
        await Assert.ThrowsAsync<ConflictException>(() => app.WithAsync(sp => ((QuestionService)sp.GetService(typeof(QuestionService))!).AnswerAsync(known.Person, second.Id, 1, [Once])));
        Assert.Equal(DeliveryState.Question, (await app.DeliveryAsync(second.Id)).State);
    }

    /// <summary>Somebody else saves the profile with another list, and the column is still missing.</summary>
    [DbFact]
    public async Task An_answer_outlives_a_new_version_that_needs_the_column_for_the_same()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known, 20));
        await known.AnswerAsync(second.Id, Always);
        await app.WorkAsync("files");
        await known.ChangeAsync(content => content with { AlwaysAsk = true });
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Check, 1), (after.State, after.Answers.Count));
        await known.PutOutAsync(second.Id);
        Assert.Equal(3, await known.VersionAsync()); // and it is learned
        Assert.True((await app.WithDbAsync(db => db.Versions.SingleAsync(x => x.ProfileId == known.Profile && x.Number == 3))).Content.AlwaysAsk);
    }

    /// <summary>From now on the same column also stands behind the name, and nobody has answered for that.</summary>
    [DbFact]
    public async Task An_answer_does_not_count_for_something_new()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known, 20));
        await known.AnswerAsync(second.Id, Always);
        await app.WorkAsync("files");
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new AppendColumn("price", " "), out _));
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Question, 0), (after.State, after.Answers.Count));
    }

    [DbFact]
    public async Task The_workbench_knows_the_answers_and_saving_there_settles_them()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known, 20));
        await known.AnswerAsync(second.Id, Once);
        await app.WorkAsync("files");
        var draft = (await app.OpenAsync(known.Person, second.Id)).Id;
        var view = await app.OutputAsync(known.Person, draft);
        Assert.Equal((0, 1), (view.Wrong, view.Draft.Saved!.Changes));
        Assert.Equal("price net", ProfileEdit.Of(view.Content, "price").Column);
        await app.SaveAsync(known.Person, draft, putOut: false);
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Check, 0, 2), (after.State, after.Answers.Count, await known.VersionAsync()));
    }

    /// <summary>A field that stays empty for once would stay empty for ever, and no later list would say so.</summary>
    [DbFact]
    public async Task The_workbench_asks_again_for_what_was_to_stay_empty_once()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Known.List(known.Tag).Replace("sku;name;", "sku;titel;", StringComparison.Ordinal));
        await known.AnswerAsync(second.Id, new TypedAnswer("name", AnswerKind.Empty, null));
        await app.WorkAsync("files");
        var view = await app.OutputAsync(known.Person, (await app.OpenAsync(known.Person, second.Id)).Id);
        Assert.Equal(("name", 0), (ProfileEdit.Of(view.Content, "name").Column, view.Draft.Saved!.Changes));
    }

    [DbFact]
    public async Task Keeping_the_old_files_or_choosing_another_profile_forgets_the_answers()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await known.AnswerAsync(second.Id, Once);
        await app.WorkAsync("files");
        await known.ChangeAsync(content => ProfileEdit.AddStep(content, "name", new PutInFront("Neu: "), out _));
        await AgainAsync(known, second.Id);
        Assert.Equal((DeliveryState.Check, 1), (await app.DeliveryAsync(second.Id) is var again ? again.State : default, again.Answers.Count));
        await app.WithAsync(sp => sp.GetRequiredService<OtherProfile>().KeepWrittenAsync(known.Person, second.Id));
        Assert.Empty((await app.DeliveryAsync(second.Id)).Answers);

        var third = await known.SendAsync(Renamed(known, 20));
        await known.AnswerAsync(third.Id, Once);
        await app.WorkAsync("files");
        var other = await known.ProfilesAsync(service => service.CopyAsync(known.Person, known.Profile));
        await app.OrdersAsync(orders => orders.ChooseAsync(known.Person, third.Id, other));
        Assert.Empty((await app.DeliveryAsync(third.Id)).Answers);
        await app.WorkAsync("files");
        Assert.Equal(DeliveryState.Question, (await app.DeliveryAsync(third.Id)).State);
    }

    /// <summary>The profile has learned the new name, and an old list is calculated once more: the old name is proposed first, but nobody takes it for granted.</summary>
    [DbFact]
    public async Task The_name_a_column_had_before_is_proposed_first()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await known.AnswerAsync(second.Id, Always);
        await app.WorkAsync("files");
        var old = await known.SendAsync(Known.List(known.Tag).Replace("d\n", "d;price net old\n", StringComparison.Ordinal).Replace("z\n", "z;9\n", StringComparison.Ordinal));
        Assert.Equal(DeliveryState.Question, old.State);
        var question = (await AskedAsync(known, old.Id))!;
        Assert.Equal(("price net", "price", null, true), (question.Columns[0].Column, question.Columns[0].Candidate, question.Written, question.MayGo));

        await AgainAsync(known, known.First);
        question = (await AskedAsync(known, known.First))!;
        Assert.Equal((true, false), (question.Written is not null, question.MayGo)); // its files are there and stay

        var third = await known.SendAsync(Known.List(known.Tag, heading: "tariff"));
        await known.AnswerAsync(third.Id, new TypedAnswer("price net", AnswerKind.Always, "tariff"));
        await app.WorkAsync("files");
        var both = await known.SendAsync(Known.List(known.Tag).Replace("d\n", "d;price net\n", StringComparison.Ordinal).Replace("z\n", "z;9\n", StringComparison.Ordinal));
        Assert.Equal(("tariff", "price net"), ((await AskedAsync(known, both.Id))!.Columns[0] is var last ? last.Column : "", last.Candidate)); // "price" is called like the field, but "price net" was the last one
    }

    /// <summary>Whoever is locked out has had a say in nothing any more.</summary>
    [DbFact]
    public async Task The_answer_of_a_disabled_account_lets_nothing_out_and_teaches_nothing()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await known.AnswerAsync(second.Id, Always);
        await app.BetweenAsync(second.Id, () => DisableAsync(known));
        Assert.Equal((DeliveryState.Check, null, 1), (await app.DeliveryAsync(second.Id) is var waits ? waits.State : default, waits.WrittenRunId, await known.VersionAsync()));

        var other = await app.AddPersonAsync("Other" + known.Tag, AppRole.Editor);
        var run = await known.RunAsync(second.Id);
        await app.OrdersAsync(orders => orders.PutOutAsync(other, second.Id, run.Id, [.. run.Input.Outputs.Select(output => output.Key)]));
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Done, 1), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));
    }

    /// <summary>The answer was the right one for the wrong column: the numbers of the articles stand where the prices were.</summary>
    [DbFact]
    public async Task An_answer_does_not_make_a_strange_list_go_out()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await known.AnswerAsync(second.Id, Always with { NewColumn = known.Tag + "a" });
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Check, 1), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));
        Assert.Contains("Preis netto", await known.ReasonsAsync(second.Id), StringComparison.Ordinal);

        await known.AnswerAsync(second.Id, Always); // another answer is possible as long as nothing has gone out
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Done, 2), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));
    }

    /// <summary>An answer that is given after somebody has looked at the result is learned as soon as that goes out.</summary>
    [DbFact]
    public async Task What_a_person_puts_out_is_learned_too()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known, 20));
        await known.AnswerAsync(second.Id, Always);
        await app.WorkAsync("files");
        Assert.Contains("Only 20", await known.ReasonsAsync(second.Id), StringComparison.Ordinal);
        Assert.Equal(1, await known.VersionAsync());
        await known.PutOutAsync(second.Id);
        Assert.Equal((DeliveryState.Done, 2), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));
    }

    [DbFact]
    public async Task A_field_can_stay_empty_for_once_unless_it_is_needed()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        Assert.Equal("Rule.AnswerNeeded", (await Assert.ThrowsAsync<RuleException>(() => known.AnswerAsync(second.Id, Once with { Kind = AnswerKind.Empty, NewColumn = null }))).Key);
        Assert.Equal("Rule.AnswerMissing", (await Assert.ThrowsAsync<RuleException>(() => known.AnswerAsync(second.Id, Once with { NewColumn = "nowhere" }))).Key);
        Assert.Equal("Rule.AnswerMissing", (await Assert.ThrowsAsync<RuleException>(() => known.AnswerAsync(second.Id))).Key);
        Assert.Equal(DeliveryState.Question, (await app.DeliveryAsync(second.Id)).State);

        var third = await known.SendAsync(Known.List(known.Tag).Replace("sku;name;", "sku;titel;", StringComparison.Ordinal));
        await known.AnswerAsync(third.Id, new TypedAnswer("name", AnswerKind.Empty, null));
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Check, 1), ((await app.DeliveryAsync(third.Id)).State, await known.VersionAsync())); // all names are gone, so a person looks at it
        Assert.Contains("Bezeichnung", await known.ReasonsAsync(third.Id), StringComparison.Ordinal);
        await known.PutOutAsync(third.Id);
        Assert.Contains("F-10001;;", await known.TextAsync(third.Id), StringComparison.Ordinal);
    }

    /// <summary>The page does not offer it, so this is somebody who writes requests by hand.</summary>
    [DbFact]
    public async Task Whoever_only_checks_answers_for_this_list_and_not_for_ever()
    {
        var known = await Known.BeginAsync(app);
        var checker = await app.AddPersonAsync("Checks" + known.Tag, AppRole.Checker);
        var second = await known.SendAsync(Renamed(known), by: checker);
        await Assert.ThrowsAsync<ForbiddenException>(() => known.AnswerAsync(checker, second.Id, Always));
        Assert.Equal((DeliveryState.Question, 0), ((await app.DeliveryAsync(second.Id)).State, (await app.DeliveryAsync(second.Id)).Answers.Count));
        await known.AnswerAsync(checker, second.Id, Once);
        await app.WorkAsync("files");
        Assert.Equal((DeliveryState.Done, 1), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));
        await Assert.ThrowsAsync<ForbiddenException>(async () => await known.AnswerAsync(await app.AddPersonAsync("Looks" + known.Tag), second.Id, Once));
    }

    /// <summary>The page was open while an administrator has made a checker of an editor.</summary>
    [DbFact]
    public async Task A_right_that_was_lost_since_the_page_was_opened_counts()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await RoleAsync(known, AppRole.Checker);
        await Assert.ThrowsAsync<ForbiddenException>(() => known.AnswerAsync(second.Id, Always));
        await RoleAsync(known, AppRole.Viewer);
        await Assert.ThrowsAsync<ForbiddenException>(() => known.AnswerAsync(second.Id, Once));
        Assert.Equal(DeliveryState.Question, (await app.DeliveryAsync(second.Id)).State);
    }

    /// <summary>The answer is given, and before the list goes out the person loses the right to change profiles: then it was good for this list only.</summary>
    [DbFact]
    public async Task Nothing_is_learned_from_somebody_who_may_not_change_profiles_any_more()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await known.AnswerAsync(second.Id, Always);
        await app.BetweenAsync(second.Id, () => RoleAsync(known, AppRole.Checker));
        Assert.Equal((DeliveryState.Done, 1), ((await app.DeliveryAsync(second.Id)).State, await known.VersionAsync()));
    }

    [DbFact]
    public async Task Nothing_goes_out_for_somebody_who_may_not_put_anything_out_any_more()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        await known.AnswerAsync(second.Id, Always);
        await app.BetweenAsync(second.Id, () => RoleAsync(known, AppRole.Viewer));
        var after = await app.DeliveryAsync(second.Id);
        Assert.Equal((DeliveryState.Check, null, 1), (after.State, after.WrittenRunId, await known.VersionAsync()));
        Assert.Contains("no longer export", await known.ReasonsAsync(second.Id), StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Of_two_answers_only_the_first_one_counts()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Renamed(known));
        var version = (await AskedAsync(known, second.Id))!.Version;
        await AnswerAsync(known, second.Id, version, Always);
        await AnswerAsync(known, second.Id, version, Always); // a double click
        await Assert.ThrowsAsync<ConflictException>(() => AnswerAsync(known, second.Id, version, Once));
        Assert.Equal(1, await app.WithDbAsync(db => db.Jobs.CountAsync(x => x.Subject == second.Id)));
        await app.WorkAsync("files");
        await Assert.ThrowsAsync<ConflictException>(() => AnswerAsync(known, second.Id, version, Always));
        Assert.Equal(1, (await app.LogAsync()).Count(line => line.DeliveryId == second.Id && line.Action == LogAction.QuestionAnswered));
    }

    /// <summary>Two lists with the same new name wait. The answer to the first one settles the other one too, but that one waits: nobody has looked at it.</summary>
    [DbFact]
    public async Task What_is_learned_helps_the_lists_that_wait()
    {
        var known = await Known.BeginAsync(app);
        var (second, third) = (await known.SendAsync(Renamed(known)), await known.SendAsync(Renamed(known)));
        await known.AnswerAsync(second.Id, Always);
        await app.WorkAsync("files");
        var after = await app.DeliveryAsync(third.Id);
        Assert.Equal((DeliveryState.Check, null), (after.State, after.WrittenRunId));
        Assert.Contains("version 2", await known.ReasonsAsync(third.Id), StringComparison.Ordinal);
    }

    private static string Renamed(Known known, int articles = 40) => Known.List(known.Tag, articles, heading: "price net");

    private Task<OpenQuestion?> AskedAsync(Known known, long delivery) => app.WithAsync(sp => ((QuestionService)sp.GetService(typeof(QuestionService))!).GetAsync(known.Person, delivery));

    private Task AnswerAsync(Known known, long delivery, int version, TypedAnswer answer) => app.WithAsync(sp => ((QuestionService)sp.GetService(typeof(QuestionService))!).AnswerAsync(known.Person, delivery, version, [answer]));

    private async Task AgainAsync(Known known, long delivery)
    {
        var run = (await app.DeliveryAsync(delivery)).RunId!.Value;
        await app.OrdersAsync(orders => orders.CalculateAgainAsync(known.Person, delivery, run));
        await app.WorkAsync("files");
    }

    private Task DisableAsync(Known known) => app.WithDbAsync(db => db.Accounts.Where(x => x.Id == known.Person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Disabled, true)));

    private Task RoleAsync(Known known, AppRole role) => app.WithDbAsync(db => db.Accounts.Where(x => x.Id == known.Person.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, role)));
}
