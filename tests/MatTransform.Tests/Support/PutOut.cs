using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Common;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Targets;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Workbench;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Support;

/// <summary>Lists on their way through a profile and out again, without a browser.</summary>
internal static class PutOut
{
    /// <summary>A list whose articles have everything that can go wrong in a file. The fourth has no price and the last one says nothing at all about itself.</summary>
    public const string List = """
        sku;name;gtin;price;weight;pack;since;active
        10001;"=HYPERLINK(""http://example.com"")";4006381333931;12,5;-1,25;10;31.01.2027;ja
        10002;"Säge; ""Groß""
        mit Koffer";;1.249,00;;1;;nein
        010003;Hammer <A&B> 'x';4006381333931;0,1;1000,125;12;01.02.2027;ja
        10004;=Zange;;auf Anfrage;0,5;1;;ja
        10005;-cmd|x;;-3,20;-7;2;;
        10006;+49 30 1234;;99;;1000;29.02.2028;nein

        """;

    /// <summary>A target with a field of every type, and with the files of <paramref name="formats"/> that hold all of them.</summary>
    /// <returns>Its key. The files are called "A", "B" and so on.</returns>
    public static async Task<string> TargetAsync(this TestApp app, params OutputFormat[] formats)
    {
        TargetField[] fields =
        [
            new("sku", "Artikelnummer", "sku", FieldType.Text) { Required = true }, new("name", "Bezeichnung", "name", FieldType.Text), new("gtin", "EAN", "gtin", FieldType.Gtin),
            new("price", "Preis netto", "price", FieldType.Money) { Required = true }, new("weight", "Gewicht", "weight", FieldType.Number), new("pack", "VPE", "pack", FieldType.WholeNumber),
            new("since", "Gültig ab", "since", FieldType.Date), new("active", "Aktiv", "active", FieldType.YesNo),
        ];
        var target = new Target { Fields = new FieldList([.. fields.Select(field => new FieldRow(field, FieldGroup.Article))]) };
        (target.Name, target.TechnicalName) = ("Target " + target.Key, "articles");
        target.NameKey = NameKey.Of(target.Name);
        await app.WithDbAsync(async db =>
        {
            db.Targets.Add(target);
            await db.SaveChangesAsync();
            db.Outputs.AddRange(formats.Index().Select(one => Output(target.Id, one.Index, one.Item)));
            return await db.SaveChangesAsync();
        });
        return target.Key;

        TargetOutput Output(long id, int place, OutputFormat format)
        {
            var name = ((char)('A' + place)).ToString();
            return new TargetOutput { TargetId = id, Name = name, NameKey = NameKey.Of(name), Place = place, Content = new Output(name, format) { Fields = [.. fields.Select(field => field.Id)], FileName = "{lieferant}-" + name } };
        }
    }

    /// <summary>No supplier is recognised by the lists it has sent until now: the tests send the same one for all of them.</summary>
    public static async Task ForgetAsync(this TestApp app)
    {
        await app.WorkAsync("files"); // what is still to go out would teach the columns once more
        await app.WithDbAsync(db => db.Profiles.ExecuteUpdateAsync(set => set.SetProperty(x => x.KnownColumns, Array.Empty<string>()).SetProperty(x => x.FileStem, (string?)null)));
    }

    /// <summary>Takes a list in and begins a profile for its supplier.</summary>
    /// <returns>The number of the draft.</returns>
    public static async Task<long> BeginAsync(this TestApp app, Person actor, string target, string supplier, string list = List)
    {
        await app.ForgetAsync();
        var delivery = await app.ReadAsync(actor, supplier + ".csv", Encoding.UTF8.GetBytes(list));
        return (await app.WithAsync(sp => sp.GetRequiredService<ProfileStart>().BeginAsync(actor, delivery.Id, supplier, target))).Draft;
    }

    /// <summary>The station where the files go out, when all rows are counted.</summary>
    public static Task<BenchView> OutputAsync(this TestApp app, Person actor, long draft) => app.CountedAsync(actor, draft, new BenchPlace(BenchStation.Output));

    /// <summary>A place in the workbench, when all rows are counted.</summary>
    public static async Task<BenchView> CountedAsync(this TestApp app, Person actor, long draft, BenchPlace place)
    {
        for (var i = 0; i < 20; i++)
        {
            var view = await app.BenchAsync(service => service.NumbersAsync(actor, draft, place, isOpen: true));
            if (!view.IsCounting)
            {
                return view;
            }
        }

        throw new TimeoutException();
    }

    /// <summary>Changes the profile as it is now.</summary>
    public static async Task ChangeAsync(this TestApp app, Person actor, long draft, Func<ProfileContent, ProfileContent> change)
    {
        var revision = await app.WithDbAsync(db => db.Drafts.Where(x => x.Id == draft).Select(x => x.Revision).SingleAsync());
        await app.BenchAsync(service => service.ChangeAsync(actor, draft, revision, (content, _) => change(content)));
    }

    /// <summary>Saves the draft the way the page does it. The job behind it is not done yet.</summary>
    public static async Task<SavedProfile> SaveAsync(this TestApp app, Person actor, long draft, bool putOut = true)
    {
        var view = await app.OutputAsync(actor, draft);
        return await app.SaveAsync(actor, draft, new SaveOrder(view.Draft.Revision, putOut, view.Output!.Seen));
    }

    public static Task<SavedProfile> SaveAsync(this TestApp app, Person actor, long draft, SaveOrder order) => app.WithAsync(sp => sp.GetRequiredService<ProfileSaver>().SaveAsync(actor, draft, order));

    /// <summary>A list that has gone out with a new profile.</summary>
    public static async Task<SavedProfile> PutOutAsync(this TestApp app, Person actor, string target, string supplier, string list = List)
    {
        var saved = await app.SaveAsync(actor, await app.BeginAsync(actor, target, supplier, list));
        await app.WorkAsync("files");
        return saved;
    }

    /// <summary>Another list of a supplier whose profile is there: read and calculated. MatTransform does not recognise it, so a person has chosen the profile, and it waits.</summary>
    public static async Task<long> CalculateAsync(this TestApp app, Person actor, long profile, string name, string list = List)
    {
        await app.ForgetAsync();
        var delivery = await app.ReadAsync(actor, name, Encoding.UTF8.GetBytes(list));
        await app.OrdersAsync(orders => orders.ChooseAsync(actor, delivery.Id, profile));
        await app.WorkAsync("files");
        return delivery.Id;
    }

    /// <summary>Opens the profile of a delivery and changes a step in it, so that there is something to save.</summary>
    /// <returns>The number of the draft.</returns>
    public static async Task<long> ReopenAsync(this TestApp app, Person actor, long delivery, Step? step = null)
    {
        var draft = (await app.OpenAsync(actor, delivery)).Id;
        var view = await app.OutputAsync(actor, draft);
        await app.BenchAsync(service => service.ChangeAsync(actor, draft, view.Draft.Revision, (content, _) => ProfileEdit.AddStep(content, "name", step ?? new FixedValue(actor.Name), out var at)));
        return draft;
    }

    /// <param name="keep">What becomes of changes from another list; nothing asks for them.</param>
    public static Task<OpenedDraft> OpenAsync(this TestApp app, Person actor, long delivery, bool? keep = null) => app.WithAsync(sp => sp.GetRequiredService<DraftOpener>().OpenAsync(actor, delivery, keep));

    public static Task<DeliveryResult> ResultAsync(this TestApp app, Person actor, long delivery) => app.WithAsync(sp => sp.GetRequiredService<ResultService>().GetAsync(actor, delivery));

    /// <summary>What somebody gets who downloads this file.</summary>
    public static async Task<byte[]> DownloadAsync(this TestApp app, Person actor, long delivery, OutputFile file)
    {
        var (_, content) = await app.WithAsync(sp => sp.GetRequiredService<ResultService>().OpenAsync(actor, delivery, file.Id));
        await using (content)
        {
            using var bytes = new MemoryStream();
            await content.CopyToAsync(bytes);
            return bytes.ToArray();
        }
    }

    public static Task OrdersAsync(this TestApp app, Func<OrderService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<OrderService>()));

    public static Task<T> BenchAsync<T>(this TestApp app, Func<WorkbenchService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<WorkbenchService>()));

    public static Task BenchAsync(this TestApp app, Func<WorkbenchService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<WorkbenchService>()));
}
