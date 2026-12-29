using MatTransform.Core.Accounts;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Infrastructure.Targets;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Targets;

[Collection(DatabaseCollection.Name)]
public sealed class TargetServiceTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Two_people_change_two_fields_at_the_same_time_and_both_changes_are_there()
    {
        var (one, two) = (await EditorAsync("One"), await EditorAsync("Two"));
        var id = await MakeAsync(one, "Gleichzeitig", "Nummer", "Preis", "Marke");
        for (var round = 0; round < 5; round++)
        {
            var view = await GetAsync(one, id);
            var (first, second) = (view.Parts.Fields.Rows[0], view.Parts.Fields.Rows[1]);
            await Task.WhenAll(SaveAsync(one, view, first, $"Nummer {round}"), SaveAsync(two, view, second, $"Preis {round}"));
            Assert.Equal([$"Nummer {round}", $"Preis {round}", "Marke"], (await GetAsync(one, id)).Parts.Fields.Rows.Select(row => row.Field.Name));
        }
    }

    [DbFact]
    public async Task Of_two_people_who_change_the_same_field_the_second_one_is_told()
    {
        var (one, two) = (await EditorAsync("First"), await EditorAsync("Second"));
        var id = await MakeAsync(one, "Dasselbe Feld", "Nummer");
        var view = await GetAsync(one, id);
        var results = await Task.WhenAll(new[] { one, two }.Select(async who =>
        {
            try
            {
                await SaveAsync(who, view, view.Parts.Fields.Rows[0], "Von " + who.Name);
                return who.Name;
            }
            catch (ConflictException)
            {
                return null;
            }
        }));
        var winner = Assert.Single(results.OfType<string>());
        Assert.Equal("Von " + winner, (await GetAsync(one, id)).Parts.Fields.Rows[0].Field.Name);
    }

    [DbFact]
    public async Task Going_through_the_fields_without_a_change_leaves_no_trace()
    {
        var editor = await EditorAsync("Looks");
        var id = await MakeAsync(editor, "Nur schauen", "Nummer", "Preis");
        var (view, before) = (await GetAsync(editor, id), (await app.LogAsync()).Count);
        var rows = view.Parts.Fields.Rows;
        Assert.Equal(rows[1].Field.Id, await SaveAsync(editor, view, rows[0], "Nummer"));
        Assert.Null(await SaveAsync(editor, view, rows[1], "Preis"));
        await TargetsAsync(targets => targets.SaveAsync(editor, id, new TargetInput("Nur schauen", null, null), view.Seen));
        Assert.Equal(before, (await app.LogAsync()).Count);
    }

    [DbFact]
    public async Task A_field_takes_its_words_and_its_place_in_the_files_with_it()
    {
        var editor = await EditorAsync("Deletes");
        var id = await MakeAsync(editor, "Löschen", "Nummer", "Preis");
        var keys = (await GetAsync(editor, id)).Parts.Fields.Rows.Select(row => row.Field.Id).ToList();
        await TargetsAsync(targets => targets.SaveWordAsync(editor, id, null, new WordInput("EK*", keys[1]), ""));
        await OutputsAsync(outputs => outputs.SaveAsync(editor, id, null, new OutputInput { Name = "Beide", Fields = keys }, ""));
        await OutputsAsync(outputs => outputs.SaveAsync(editor, id, null, new OutputInput { Name = "Nur Nummern", Fields = [keys[0]] }, ""));

        Assert.Equal(["Beide", "Nur Nummern"], await TargetsAsync(targets => targets.OutputsOfAsync(editor, id, keys[0])));
        var refused = await Assert.ThrowsAsync<RuleException>(() => DeleteFieldAsync(editor, id, keys[0]));
        Assert.Equal(("Rule.LastFieldOf", "Nur Nummern"), (refused.Key, refused.Values[0]));
        Assert.Equal(2, (await GetAsync(editor, id)).Parts.Fields.Rows.Count);

        Assert.Equal("Preis", await DeleteFieldAsync(editor, id, keys[1]));
        var after = await GetAsync(editor, id);
        Assert.Equal(["Nummer"], after.Parts.Fields.Rows.Select(row => row.Field.Name));
        Assert.Equal(["samename"], after.Parts.Words.Rows.Select(row => row.Key));
        Assert.Equal([1, 1], after.Outputs.Select(output => output.Fields));
    }

    [DbFact]
    public async Task Names_are_there_once_also_when_two_people_take_them_at_the_same_moment()
    {
        var editor = await EditorAsync("Names");
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            try
            {
                await MakeAsync(editor, "Doppelt");
                return "";
            }
            catch (RuleException ex)
            {
                return ex.Key + " " + ex.Field;
            }
        }));
        Assert.Equal(["", "Rule.NameTaken Name", "Rule.NameTaken Name", "Rule.NameTaken Name"], results.Order());
        Assert.Equal("Rule.NameTaken", (await Assert.ThrowsAsync<RuleException>(() => MakeAsync(editor, "DOPPELT"))).Key);
    }

    [DbFact]
    public async Task Only_who_may_edit_changes_something_and_everybody_can_look()
    {
        var editor = await EditorAsync("May");
        var id = await MakeAsync(editor, "Rechte", "Nummer");
        foreach (var role in new[] { AppRole.Viewer, AppRole.Checker })
        {
            var person = await app.AddPersonAsync("Only" + role, role);
            Assert.Contains(await TargetsAsync(targets => targets.ListAsync(person)), line => line is { Name: "Rechte", Fields: 1 });
            Assert.Equal("Rechte", (await GetAsync(person, id)).Name);
            await Assert.ThrowsAsync<ForbiddenException>(() => MakeAsync(person, "Nein"));
            await Assert.ThrowsAsync<ForbiddenException>(() => TargetsAsync(targets => targets.DeleteAsync(person, id)));
            await Assert.ThrowsAsync<ForbiddenException>(() => TargetsAsync(targets => targets.SaveWordAsync(person, id, null, new WordInput("x", "y"), "")));
            await Assert.ThrowsAsync<ForbiddenException>(() => OutputsAsync(outputs => outputs.PreviewAsync(person, id, new OutputInput())));
        }

        // the right is gone since the page was opened
        await app.WithDbAsync(db => db.Accounts.Where(x => x.Id == editor.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.Role, AppRole.Viewer)));
        await Assert.ThrowsAsync<ForbiddenException>(() => TargetsAsync(targets => targets.DeleteAsync(editor, id)));
    }

    [DbFact]
    public async Task A_target_goes_with_everything_in_it()
    {
        var editor = await EditorAsync("Gone");
        var id = await MakeAsync(editor, "Weg damit", "Nummer");
        var field = (await GetAsync(editor, id)).Parts.Fields.Rows[0].Field.Id;
        await OutputsAsync(outputs => outputs.SaveAsync(editor, id, null, new OutputInput { Name = "Datei", Fields = [field] }, ""));
        Assert.Equal("Weg damit", await TargetsAsync(targets => targets.DeleteAsync(editor, id)));
        Assert.Equal(0, await app.WithDbAsync(db => db.Outputs.CountAsync(x => x.TargetId == id)));
        await Assert.ThrowsAsync<NotFoundException>(() => GetAsync(editor, id));
        await Assert.ThrowsAsync<NotFoundException>(() => TargetsAsync(targets => targets.DeleteAsync(editor, id)));
        await Assert.ThrowsAsync<NotFoundException>(() => TargetsAsync(targets => targets.SaveAsync(editor, id, new TargetInput("x", null, null), "")));
        Assert.Equal(
            [LogAction.TargetAdded, LogAction.FieldAdded, LogAction.OutputAdded, LogAction.TargetDeleted],
            (await app.LogAsync()).Where(line => line.AccountId == editor.Id).Select(line => line.Action));
    }

    [DbFact]
    public async Task Words_are_sorted_and_a_new_one_wins()
    {
        var editor = await EditorAsync("Words");
        var id = await MakeAsync(editor, "Wörter", "Nummer");
        var field = (await GetAsync(editor, id)).Parts.Fields.Rows[0].Field.Id;
        await TargetsAsync(targets => targets.SaveWordAsync(editor, id, null, new WordInput("Artikel", field), ""));
        await TargetsAsync(targets => targets.SaveWordAsync(editor, id, null, new WordInput("Art*Nr*", field), ""));
        var parts = (await GetAsync(editor, id)).Parts;
        Assert.Equal(["Art*Nr*", "Artikel", null], parts.Words.Rows.Select(row => row.Word?.Word));
        var turned = parts.Words.Rows.Select(row => row.Key).Reverse().ToList();
        await TargetsAsync(targets => targets.OrderWordsAsync(editor, id, turned, parts.SeenOrderOfWords()));
        Assert.Equal(turned, (await GetAsync(editor, id)).Parts.Words.Rows.Select(row => row.Key));
        await Assert.ThrowsAsync<ConflictException>(() => TargetsAsync(targets => targets.OrderWordsAsync(editor, id, turned, parts.SeenOrderOfWords())));
    }

    private Task<Person> EditorAsync(string name) => app.AddPersonAsync(name, AppRole.Editor);

    private Task<TargetView> GetAsync(Person who, long id) => TargetsAsync(targets => targets.GetAsync(who, id));

    private async Task<long> MakeAsync(Person who, string name, params string[] fields)
    {
        var id = await TargetsAsync(targets => targets.SaveAsync(who, null, new TargetInput(name, null, null), ""));
        foreach (var field in fields)
        {
            await TargetsAsync(targets => targets.SaveFieldAsync(who, id, null, new FieldInput { Name = field, TechnicalName = field }, ""));
        }

        return id;
    }

    private Task<string?> SaveAsync(Person who, TargetView view, FieldRow row, string name) => TargetsAsync(targets =>
        targets.SaveFieldAsync(who, view.Id, row.Field.Id, FieldInput.Of(row, view.Parts.Words.Of(row.Field.Id), "de") with { Name = name }, view.Parts.SeenField(row.Field.Id)));

    private async Task<string> DeleteFieldAsync(Person who, long id, string key)
    {
        var seen = (await GetAsync(who, id)).Parts.SeenField(key);
        return await TargetsAsync(targets => targets.DeleteFieldAsync(who, id, key, seen));
    }

    private Task<T> TargetsAsync<T>(Func<TargetService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<TargetService>()));

    private Task TargetsAsync(Func<TargetService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<TargetService>()));

    private Task OutputsAsync(Func<OutputService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<OutputService>()));
}
