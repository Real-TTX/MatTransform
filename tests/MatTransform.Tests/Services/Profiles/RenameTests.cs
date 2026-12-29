using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rights;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Workbench;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Profiles;

/// <summary>The supplier is called something else, and so are the fields that say who it is.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RenameTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task What_holds_the_old_name_gets_the_new_one_as_a_new_version()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => Named(content, known.Name));
        var name = "Tannhof " + known.Tag;
        Assert.Equal(["Bezeichnung"], await RenameAsync(known, known.Profile, name));
        var version = await NewestAsync(known.Profile);
        Assert.Equal((3, $"Bezeichnung: „{name}“ statt „{known.Name}“"), (version.Number, version.Title.Text("de")));
        Assert.Equal([new FixedValue(name)], ProfileEdit.StepsOf(version.Content, "name"));

        await app.WorkAsync("files");
        var next = await known.SendAsync(); // other files come out, so somebody has to look
        Assert.Equal(DeliveryState.Check, next.State);
        await known.PutOutAsync(next.Id);
        Assert.Contains(name, await known.TextAsync(next.Id), StringComparison.Ordinal);
        Assert.Equal(DeliveryState.Done, (await known.SendAsync()).State);
    }

    [DbFact]
    public async Task Without_such_a_field_there_is_no_new_version()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => Named(content, "Pellin"));
        Assert.Empty(await RenameAsync(known, known.Profile, "Tannhof " + known.Tag));
        Assert.Equal(2, await known.VersionAsync());
    }

    /// <summary>A copy still says who it was made from.</summary>
    [DbFact]
    public async Task A_copy_gives_up_the_name_of_the_original()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => Named(content, known.Name));
        var copy = await known.ProfilesAsync(service => service.CopyAsync(known.Person, known.Profile));
        var name = "Lindvogel " + known.Tag;
        Assert.Equal(["Bezeichnung"], await RenameAsync(known, copy, name));
        var version = await NewestAsync(copy);
        Assert.Equal((2, $"Bezeichnung: „{name}“ statt „{known.Name}“"), (version.Number, version.Title.Text("de")));
        Assert.Equal([new FixedValue(name)], ProfileEdit.StepsOf(version.Content, "name"));
        Assert.Equal([new FixedValue(known.Name)], ProfileEdit.StepsOf((await NewestAsync(known.Profile)).Content, "name"));
    }

    /// <summary>Whoever is changing the profile at this moment has the new name too, and no conflict with the new version.</summary>
    [DbFact]
    public async Task Open_changes_go_on_from_the_new_version()
    {
        var known = await Known.BeginAsync(app);
        await known.ChangeAsync(content => Named(content, known.Name));
        var draft = (await app.OpenAsync(known.Person, known.First)).Id;
        await app.ChangeAsync(known.Person, draft, content => content with { AlwaysAsk = true });
        var name = "Tannhof " + known.Tag;
        await RenameAsync(known, known.Profile, name);
        await app.WorkAsync("files");
        var view = await app.OutputAsync(known.Person, draft);
        Assert.Equal((name, 3, 3, 1), (view.Draft.Name, view.Draft.Saved!.Began, view.Draft.Saved.Current, view.Draft.Saved.Changes));
        Assert.Equal([new FixedValue(name)], ProfileEdit.StepsOf(view.Content, "name"));
        Assert.Equal(4, (await app.SaveAsync(known.Person, draft, putOut: false)).Number);
    }

    [DbFact]
    public async Task The_words_it_has_taught_carry_the_new_name()
    {
        var known = await Known.BeginAsync(app);
        var second = await known.SendAsync(Known.List(known.Tag, heading: "price net"));
        await known.AnswerAsync(second.Id, new TypedAnswer("price", AnswerKind.Always, "price net"));
        await app.WorkAsync("files");
        await RenameAsync(known, known.Profile, "Tannhof " + known.Tag);
        var words = await app.WithDbAsync(db => db.Targets.Where(x => x.Key == known.Target).Select(x => x.Words).SingleAsync());
        Assert.Equal("Tannhof " + known.Tag, words.Rows[^1].LearnedFrom);
        await app.DeliveriesAsync(service => service.DeleteAsync(known.Person, second.Id)); // so they can still be taken back
        Assert.DoesNotContain((await app.WithDbAsync(db => db.Targets.Where(x => x.Key == known.Target).Select(x => x.Words).SingleAsync())).Rows, row => row.LearnedFrom is not null);
    }

    private static ProfileContent Named(ProfileContent content, string name) => ProfileEdit.AddStep(content with { Profile = content.Profile with { Fields = [.. content.Profile.Fields.Where(field => field.FieldId != "name")] } }, "name", new FixedValue(name), out _);

    /// <returns>What the page has said before.</returns>
    private async Task<IReadOnlyList<string>> RenameAsync(Known known, long profile, string name)
    {
        var view = await known.ProfilesAsync(service => service.GetAsync(known.Person, profile));
        await app.WithAsync(sp => sp.GetRequiredService<ProfileService>().SaveDetailsAsync(known.Person, profile, name, null, view.Seen));
        return view.Named;
    }

    private Task<ProfileVersion> NewestAsync(long profile) => app.WithDbAsync(db => db.Versions.AsNoTracking().Where(x => x.ProfileId == profile).OrderByDescending(x => x.Number).FirstAsync());
}
