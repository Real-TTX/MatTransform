using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Workbench;

/// <summary>A profile on its way from the first proposal to one without errors.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WorkbenchServiceTests(SampleApp app) : IClassFixture<SampleApp>
{
    private static readonly BenchPlace Price = new(BenchStation.Fields, "price_net");

    /// <summary>40 articles with prices as people type them; two have none.</summary>
    private static byte[] List(int rows = 40) => Encoding.UTF8.GetBytes("Artikel-Nr.;Bezeichnung;Netto-EK;Notiz\n" + string.Concat(Enumerable.Range(1, rows).Select(i => $"T-{i};  Hammer {i} ;{(i is 7 or 9 ? "auf Anfrage" : $"{i},50 €")};{i}\n")));

    [DbFact]
    public async Task A_profile_begins_with_what_is_known_and_its_delivery_says_so()
    {
        var person = await PersonAsync();
        var delivery = await app.ReadAsync(person, "tannhof_preise.csv", List());
        var choice = await StartAsync(service => service.GetAsync(person, delivery.Id));
        Assert.Equal(("Tannhof", 40, 4), (choice!.Supplier, choice.Rows, choice.Columns));

        var (id, _) = await StartAsync(service => service.BeginAsync(person, delivery.Id, "  Tannhof Werkzeuge ", choice.Targets[0].Key));
        var view = await ExactAsync(person, id, Price);
        Assert.Equal(("Tannhof Werkzeuge", 4), (view.Draft.Name, view.Filled)); // three columns and the supplier
        Assert.Equal("Netto-EK", view.Field!.Mark.Column);
        Assert.Equal(DeliveryState.Drafting, (await app.DeliveryAsync(delivery.Id)).State);
        Assert.Null(await StartAsync(service => service.GetAsync(person, delivery.Id)));
        await Assert.ThrowsAsync<ConflictException>(() => StartAsync(service => service.BeginAsync(person, delivery.Id, "Another", choice.Targets[0].Key)));

        var line = (await app.DeliveriesAsync(service => service.GetAsync(person, delivery.Id))).Draft;
        Assert.Equal((id, "Tannhof Werkzeuge", 4, view.Wrong), (line!.Id, line.Supplier, line.Filled, line.Wrong));
    }

    [DbFact]
    public async Task A_supplier_has_one_draft_only()
    {
        var person = await PersonAsync();
        await app.BeginAsync(person, "a.csv", List(), "Pellin");
        var second = await app.ReadAsync(person, "b.csv", List());
        var target = (await StartAsync(service => service.GetAsync(person, second.Id)))!.Targets[0].Key;
        foreach (var (name, key) in new[] { (" PELLIN ", "Rule.SupplierTaken"), ("", "Rule.SupplierMissing"), (null, "Rule.SupplierMissing") })
        {
            Assert.Equal((key, "Name"), Told(await Assert.ThrowsAsync<RuleException>(() => StartAsync(service => service.BeginAsync(person, second.Id, name, target)))));
        }

        Assert.Equal("Rule.TargetMissing", (await Assert.ThrowsAsync<RuleException>(() => StartAsync(service => service.BeginAsync(person, second.Id, "Falkner", "nothing")))).Key);
        Assert.Equal(DeliveryState.Choosing, (await app.DeliveryAsync(second.Id)).State);
    }

    [DbFact]
    public async Task An_error_is_shown_counted_and_solved_without_anything_jumping()
    {
        var (person, id) = await BeginAsync();
        var view = await ExactAsync(person, id, Price);
        var finding = Assert.Single(view.Field!.Findings).Finding;
        Assert.Equal((ProblemCode.NotANumber, 2, true), (finding.Code, finding.Rows, finding.Blocks));
        Assert.Equal([7, 9], view.Field.Rows.Take(2).Select(row => row.Number - 1));
        Assert.Equal(FieldStatus.Error, view.Field.Mark.Status);
        Assert.Contains(view.Field.Chips, chip => chip.IsBad && chip.Rows == 2);

        var tried = await WithAsync(service => service.TryStepAsync(person, id, Price.Field!, null, (content, _) => (ProfileEdit.AddStep(content, Price.Field!, new EmptyWhen("auf Anfrage"), out var at), at)));
        Assert.Contains(tried, value => value.Before.Value.AsText() == "auf Anfrage");

        var before = view.Field.Rows.Select(row => row.Number).ToList();
        await ChangeAsync(person, id, view.Draft.Revision, content => ProfileEdit.AddStep(content, Price.Field!, new EmptyWhen("auf Anfrage"), out _));
        var after = await ExactAsync(person, id, Price);
        Assert.DoesNotContain(after.Field!.Findings, one => one.Finding.Code == ProblemCode.NotANumber);
        Assert.Equal(before, after.Field.Rows.Select(row => row.Number));
        Assert.Equal(view.Draft.Revision + 1, after.Draft.Revision);
    }

    [DbFact]
    public async Task The_same_holds_when_only_one_spelling_is_shown()
    {
        var (person, id) = await BeginAsync();
        var view = await ExactAsync(person, id, Price);
        var place = Price with { Shape = view.Field!.Chips.Single(chip => chip.IsBad).Id };
        view = await ExactAsync(person, id, place);
        Assert.Equal([8, 10], view.Field!.Rows.Select(row => row.Number));
        await ChangeAsync(person, id, view.Draft.Revision, content => ProfileEdit.AddStep(content, Price.Field!, new EmptyWhen("auf Anfrage"), out _));
        Assert.Equal([8, 10], (await ExactAsync(person, id, place)).Field!.Rows.Select(row => row.Number));
    }

    [DbFact]
    public async Task Two_people_do_not_overwrite_each_other()
    {
        var (person, id) = await BeginAsync();
        var other = await PersonAsync();
        var (mine, theirs) = ((await ExactAsync(person, id, Price)).Draft.Revision, (await ExactAsync(other, id, Price)).Draft.Revision);
        await ChangeAsync(person, id, mine, content => ProfileEdit.AddStep(content, Price.Field!, new RoundTo(2), out _));
        await Assert.ThrowsAsync<ConflictException>(() => ChangeAsync(other, id, theirs, content => ProfileEdit.AddStep(content, Price.Field!, new RoundTo(1), out _)));
        await Assert.ThrowsAsync<ConflictException>(() => WithAsync(service => service.SetColumnAsync(other, id, theirs, "brand", "Notiz")));
        await Assert.ThrowsAsync<ConflictException>(() => WithAsync(service => service.RenameAsync(other, id, theirs, "Somebody")));
        var view = await ExactAsync(other, id, Price);
        Assert.Equal(new RoundTo(2), ProfileEdit.StepsOf(view.Content, Price.Field!)[^1]);
    }

    /// <summary>Two buttons in a row, or one pressed twice: of two that come at the same moment one wins, and the step is there once.</summary>
    [DbFact]
    public async Task Of_two_changes_at_the_same_moment_one_wins()
    {
        var (person, id) = await BeginAsync();
        var start = (await ExactAsync(person, id, Price)).Draft.Revision;
        await ChangeAsync(person, id, start, content => ProfileEdit.AddStep(ProfileEdit.AddStep(content, Price.Field!, new RoundTo(2), out _), Price.Field!, new RoundTo(1), out _));
        var steps = ProfileEdit.StepsOf((await ExactAsync(person, id, Price)).Content, Price.Field!).Count;
        var key = StepKeys.Of(ProfileEdit.StepsOf((await ExactAsync(person, id, Price)).Content, Price.Field!))[0];
        var tries = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Record.ExceptionAsync(() => ChangeAsync(person, id, start + 1, content => ProfileEdit.RemoveStep(content, Price.Field!, key)))));
        Assert.Single(tries, one => one is null);
        Assert.All(tries.OfType<Exception>(), one => Assert.IsType<ConflictException>(one));
        var view = await ExactAsync(person, id, Price);
        Assert.Equal((steps - 1, start + 2), (ProfileEdit.StepsOf(view.Content, Price.Field!).Count, view.Draft.Revision));
    }

    [DbFact]
    public async Task A_change_that_changes_nothing_leaves_the_revision_alone()
    {
        var (person, id) = await BeginAsync();
        await ChangeAsync(person, id, 1, content => content);
        Assert.Equal(1, (await ExactAsync(person, id, Price)).Draft.Revision);
    }

    [DbFact]
    public async Task Another_column_brings_the_steps_it_needs_and_none_that_is_not_there()
    {
        var (person, id) = await BeginAsync();
        await WithAsync(service => service.SetColumnAsync(person, id, 1, "price_list", "Netto-EK"));
        var view = await ExactAsync(person, id, new BenchPlace(BenchStation.Fields, "price_list"));
        Assert.IsType<FirstNumber>(Assert.Single(view.Field!.Mapping.Steps));
        await Assert.ThrowsAsync<NotFoundException>(() => WithAsync(service => service.SetColumnAsync(person, id, 2, "price_list", "No column")));
        await Assert.ThrowsAsync<NotFoundException>(() => WithAsync(service => service.SetColumnAsync(person, id, 2, "no_field", "Netto-EK")));
        await WithAsync(service => service.SetColumnAsync(person, id, 2, "price_list", null));
        Assert.False((await ExactAsync(person, id, new BenchPlace(BenchStation.Fields, "price_list"))).Field!.Mark.IsFilled);
    }

    [DbFact]
    public async Task The_reading_is_set_and_taken_back()
    {
        var (person, id) = await BeginAsync();
        var place = new BenchPlace(BenchStation.Reading);
        var view = await ExactAsync(person, id, place);
        Assert.Equal((1, ';', 40), (view.Reading!.Used.HeaderRow, view.Reading.Used.Delimiter, view.Count.Rows));
        await ChangeAsync(person, id, 1, content => ProfileEdit.Read(content, content.Profile.Reading with { HeaderRow = 3 }, null, null));
        view = await ExactAsync(person, id, place);
        Assert.Equal((3, 38, 1), (view.Reading!.Used.HeaderRow, view.Count.Rows, view.Reading.Recognised!.HeaderRow));
        Assert.Contains(view.Marks, mark => mark.IsColumnGone);
        await WithAsync(service => service.ResetReadingAsync(person, id, 2));
        view = await ExactAsync(person, id, place);
        Assert.Equal((1, false), (view.Reading!.Used.HeaderRow, view.Marks.Any(mark => mark.IsColumnGone)));

        await ChangeAsync(person, id, 3, content => ProfileEdit.Read(content, content.Profile.Reading with { Kind = Engine.Reading.FileKind.Json }, null, null));
        view = await ExactAsync(person, id, place);
        Assert.Equal(FileTrouble.OtherKind, view.Failure!.Trouble); // the file is fine, so nobody is sent for a new one
        Assert.NotNull(view.Reading!.Table); // what stands in the file is still to be seen
    }

    [DbFact]
    public async Task What_a_draft_uses_cannot_be_deleted_and_with_the_delivery_the_draft_goes()
    {
        var (person, id) = await BeginAsync();
        var delivery = (await ExactAsync(person, id, Price)).Draft.Delivery!.Value;
        var refused = await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<Infrastructure.Targets.TargetService>();
            await service.DeleteAsync(person, app.Target);
        }));
        Assert.Equal("Rule.TargetInUse", refused.Key);

        var checker = await app.AddPersonAsync("Checker", AppRole.Checker);
        await Assert.ThrowsAsync<ForbiddenException>(() => app.DeliveriesAsync(service => service.DeleteAsync(checker, delivery)));
        await app.DeliveriesAsync(service => service.DeleteAsync(person, delivery));
        Assert.False(await app.WithDbAsync(db => db.Drafts.AnyAsync(x => x.Id == id)));
        await Assert.ThrowsAsync<NotFoundException>(() => WithAsync(service => service.ViewAsync(person, id, Price)));
    }

    [DbFact]
    public async Task Whoever_may_not_edit_profiles_gets_nothing()
    {
        var (_, id) = await BeginAsync();
        var checker = await app.AddPersonAsync("Looking", AppRole.Checker);
        await Assert.ThrowsAsync<ForbiddenException>(() => WithAsync(service => service.ViewAsync(checker, id, Price)));
        await Assert.ThrowsAsync<ForbiddenException>(() => ChangeAsync(checker, id, 1, content => content));

        var demoted = await PersonAsync(); // signed in with a right that was taken away since
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == demoted.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Viewer)));
        await Assert.ThrowsAsync<ForbiddenException>(() => ChangeAsync(demoted, id, 1, content => ProfileEdit.AddStep(content, Price.Field!, new RoundTo(2), out _)));
    }

    private async Task<(Person Person, long Draft)> BeginAsync()
    {
        var person = await PersonAsync();
        return (person, await app.BeginAsync(person, "list.csv", List(), "Supplier " + Guid.NewGuid().ToString("N")[..8]));
    }

    private Task<Person> PersonAsync() => app.AddPersonAsync("Editor" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);

    /// <summary>The view with exact numbers.</summary>
    private async Task<BenchView> ExactAsync(Person person, long id, BenchPlace place)
    {
        for (var i = 0; i < 20; i++)
        {
            var view = await WithAsync(service => service.NumbersAsync(person, id, place, isOpen: true));
            if (!view.IsCounting)
            {
                return view;
            }
        }

        throw new TimeoutException();
    }

    private Task ChangeAsync(Person person, long id, int revision, Func<ProfileContent, ProfileContent> change) =>
        WithAsync(service => service.ChangeAsync(person, id, revision, (content, _) => change(content)));

    private Task<T> StartAsync<T>(Func<ProfileStart, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<ProfileStart>()));

    private Task<T> WithAsync<T>(Func<WorkbenchService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<WorkbenchService>()));

    private Task WithAsync(Func<WorkbenchService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<WorkbenchService>()));

    private static (string Key, string? Field) Told(RuleException told) => (told.Key, told.Field);
}
