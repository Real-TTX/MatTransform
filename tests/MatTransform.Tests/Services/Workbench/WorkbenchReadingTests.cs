using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Targets;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Services.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Workbench;

/// <summary>What the workbench does by itself: it proposes columns and ways out, and it notices when something is gone.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WorkbenchReadingTests(SampleApp app) : IClassFixture<SampleApp>
{
    private const string TwoHeadings = "Preisliste;2027;;\nNr;Text;Preis;Info\nArtikel-Nr.;Bezeichnung;Netto-EK;Marke\nT-1;Hammer;1,50;Falkner\nT-2;Zange;2,50;Falkner\nT-3;Bohrer;3,50;Pellin\n";

    [DbFact]
    public async Task Another_heading_row_brings_a_new_proposal_and_leaves_alone_what_a_person_chose()
    {
        var (person, id) = await BeginAsync("headings.csv", TwoHeadings);
        await ReadAsync(person, id, 1, content => ProfileEdit.Read(content, content.Profile.Reading with { HeaderRow = 2 }, null, null));
        Assert.True((await ExactAsync(person, id, "sku")).Columns is [.., { Name: "Info" }]);
        await WithAsync(service => service.SetColumnAsync(person, id, 2, "description", "Info"));
        await ReadAsync(person, id, 3, content => ProfileEdit.Read(content, content.Profile.Reading with { HeaderRow = 3 }, null, null));
        var profile = (await ExactAsync(person, id, "price_net")).Content.Profile;
        Assert.Equal(("Artikel-Nr.", "Netto-EK", "Info"), (ProfileEdit.ColumnOf(profile, "sku"), ProfileEdit.ColumnOf(profile, "price_net"), ProfileEdit.ColumnOf(profile, "description")));
    }

    [DbFact]
    public async Task Values_inside_a_value_are_columns_of_their_own()
    {
        const string json = """[{"sku":"P-1","title":{"de":"Lampe","en":"Lamp"},"pricing":{"net":12.5}},{"sku":"P-2","title":{"de":"Leuchte","en":"Light"},"pricing":{"net":13}}]""";
        var (person, id) = await BeginAsync("inside.json", json);
        var view = await ExactAsync(person, id, "price_net");
        Assert.Equal(["sku", "title / de", "title / en", "pricing / net"], view.Columns.Select(column => column.Name));
        Assert.Equal(("pricing / net", FieldStatus.Good), (view.Field!.Mark.Column, view.Field.Mark.Status));
    }

    [DbFact]
    public async Task A_step_is_proposed_that_solves_the_error_and_never_one_that_is_there()
    {
        var (person, id) = await BeginAsync("advice.csv", "Artikel-Nr.;Bezeichnung;Netto-EK\n" + string.Concat(Enumerable.Range(1, 9).Select(i => $"{(i == 6 ? "" : "T-" + i)};Hammer {i};{(i == 4 ? "auf Anfrage" : i + ",50 €")}\n")));
        var found = Assert.Single((await ExactAsync(person, id, "price_net")).Field!.Findings);
        var advice = found.Advice.First(one => one.Step is not null);
        Assert.Equal((AdvicePlace.Step, new EmptyWhen("auf Anfrage"), true), (advice.Place, advice.Step, advice.Solves));

        await WithAsync(service => service.ChangeAsync(person, id, 1, (content, fields) => ProfileEdit.AddStep(content, "price_net", advice.Step!, out _)));
        Assert.Empty((await ExactAsync(person, id, "price_net")).Field!.Findings);
        found = Assert.Single((await ExactAsync(person, id, "sku")).Field!.Findings);
        Assert.Equal((ProblemCode.Missing, new WhenEmpty(""), false), (found.Finding.Code, found.Advice[^1].Step, found.Advice[^1].Solves));
        await WithAsync(service => service.ChangeAsync(person, id, 2, (content, fields) => ProfileEdit.AddStep(content, "sku", new WhenEmpty("fehlt") { Off = true }, out _)));
        Assert.NotNull(Assert.Single(Assert.Single((await ExactAsync(person, id, "sku")).Field!.Findings).Advice).Rule);
    }

    [DbFact]
    public async Task Rows_that_are_headings_are_called_so_and_can_be_left_out()
    {
        const string list = "Artikel-Nr.;Bezeichnung;Netto-EK;Marke;EAN;Gruppe;Farbe;VPE\nZZ;Lacke;;;;;;\nT-1;Tiefgrund;1,50;Falkner;;Lacke;weiß;1\nT-2;Holzlasur;2,50;Falkner;;Lacke;braun;1\nT-3;Buntlack;3,50;Falkner;;Lacke;rot;";
        var (person, id) = await BeginAsync("between.csv", list + "1\n");
        var found = Assert.Single((await ExactAsync(person, id, "pack_size")).Field!.Findings);
        Assert.Equal((true, new DropWhen(new Condition("VPE", Comparison.IsEmpty))), (found.IsHeading, Assert.Single(found.Advice).Rule));
        (person, id) = await BeginAsync("among.csv", list + "\n");
        Assert.False(Assert.Single((await ExactAsync(person, id, "pack_size")).Field!.Findings).IsHeading); // an article without a value is among them
    }

    [DbFact]
    public async Task A_chosen_spelling_does_not_stand_in_the_way_of_a_column_that_is_gone()
    {
        var (person, id) = await BeginAsync("chips.csv", TwoHeadings);
        await ReadAsync(person, id, 1, content => ProfileEdit.Read(content, content.Profile.Reading with { HeaderRow = 3 }, null, null));
        var chip = (await ExactAsync(person, id, "price_net")).Field!.Chips[0].Id;
        await WithAsync(service => service.SetColumnAsync(person, id, 2, "price_net", "Netto-EK"));
        await ReadAsync(person, id, 3, content => ProfileEdit.Read(content, content.Profile.Reading with { HeaderRow = 2 }, null, null));
        Assert.True((await ExactAsync(person, id, "price_net", chip)).Field!.Mark.IsColumnGone);
    }

    [DbFact]
    public async Task A_change_that_is_taken_back_is_not_counted_again()
    {
        var (person, id) = await BeginAsync("back.csv", TwoHeadings);
        await WithAsync(service => service.SetColumnAsync(person, id, 1, "description", "Marke"));
        var key = (await ExactAsync(person, id, "description")).Count.Key;
        await WithAsync(service => service.SetColumnAsync(person, id, 2, "description", "Bezeichnung"));
        Assert.NotEqual(key, (await ExactAsync(person, id, "description")).Count.Key);
        await WithAsync(service => service.SetColumnAsync(person, id, 3, "description", "Marke"));
        Assert.Equal(key, (await ExactAsync(person, id, "description")).Count.Key);
    }

    [DbFact]
    public async Task Of_two_people_who_begin_with_the_same_supplier_one_is_told()
    {
        var person = await PersonAsync();
        var name = "Falkner " + person.Id;
        var target = await app.WithDbAsync(db => db.Targets.Where(x => x.Id == app.Target).Select(x => x.Key).SingleAsync());
        var deliveries = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            deliveries.Add((await app.ReadAsync(person, $"same{i}.csv", Encoding.UTF8.GetBytes(TwoHeadings + i))).Id);
        }

        var tries = await Task.WhenAll(deliveries.Select((one, i) => Record.ExceptionAsync(() => app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().BeginAsync(person, one, i % 2 == 0 ? name : name.ToUpperInvariant(), target)))));
        Assert.Single(tries, one => one is null);
        Assert.All(tries.OfType<Exception>(), one => Assert.Equal("Rule.SupplierTaken", Assert.IsType<RuleException>(one).Key));
        Assert.NotNull((await app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().FindAsync(person, $"  {name.ToUpperInvariant()} "))).Draft);
    }

    [DbFact]
    public async Task The_supplier_stands_in_its_field_until_somebody_writes_something_else()
    {
        var (person, id) = await BeginAsync("supplier.csv", TwoHeadings);
        var name = "Lindvogel " + person.Id;
        await WithAsync(service => service.RenameAsync(person, id, 1, name));
        Assert.Equal([new FixedValue(name)], ProfileEdit.StepsOf((await ExactAsync(person, id, "supplier")).Content, "supplier"));
    }

    [DbFact]
    public async Task A_field_that_the_target_loses_is_named_and_can_be_forgotten()
    {
        var (person, id) = await BeginAsync("lost.csv", TwoHeadings);
        await WithAsync(service => service.SetColumnAsync(person, id, 1, "category", "Marke"));
        await app.WithAsync(async sp =>
        {
            var targets = sp.GetRequiredService<TargetService>();
            Assert.Contains("Supplier " + person.Id, await targets.ProfilesOfAsync(person, app.Target, "category"));
            await targets.DeleteFieldAsync(person, app.Target, "category", (await targets.GetAsync(person, app.Target)).Parts.SeenField("category"));
        });
        var gone = Assert.Single((await ExactAsync(person, id, "sku")).Gone);
        Assert.Equal("category", gone.Id);
        Assert.NotEmpty(gone.Name);
        await WithAsync(service => service.ChangeAsync(person, id, 2, (content, _) => ProfileEdit.Forget(content, "category")));
        Assert.Empty((await ExactAsync(person, id, "sku")).Gone);
    }

    private async Task<(Person Person, long Draft)> BeginAsync(string file, string text)
    {
        var person = await PersonAsync();
        return (person, await app.BeginAsync(person, file, Encoding.UTF8.GetBytes(text), "Supplier " + person.Id));
    }

    private Task<Person> PersonAsync() => app.AddPersonAsync("Editor" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);

    private async Task<BenchView> ExactAsync(Person person, long id, string field, string? shape = null)
    {
        for (var i = 0; i < 20; i++)
        {
            var view = await WithAsync(service => service.NumbersAsync(person, id, new BenchPlace(BenchStation.Fields, field) { Shape = shape }, isOpen: true));
            if (!view.IsCounting)
            {
                return view;
            }
        }

        throw new TimeoutException();
    }

    private Task ReadAsync(Person person, long id, int revision, Func<ProfileContent, ProfileContent> change) => WithAsync(service => service.ReadAsync(person, id, revision, change));

    private Task<T> WithAsync<T>(Func<WorkbenchService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<WorkbenchService>()));

    private Task WithAsync(Func<WorkbenchService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<WorkbenchService>()));
}
