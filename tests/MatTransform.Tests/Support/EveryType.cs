using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Rights;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;
using Microsoft.EntityFrameworkCore;
using MatTransform.Engine.Writing;

namespace MatTransform.Tests.Support;

/// <summary>A supplier whose list has a column for every type of field, called like the field. Only the number of the article has to be there.</summary>
internal static class EveryType
{
    public const string Columns = "sku;name;gtin;price;weight;pack;since;active\n";

    public static async Task<(Person Person, long Draft)> BeginEveryAsync(this TestApp app, string rows)
    {
        var person = await app.AddPersonAsync("Solver" + Guid.NewGuid().ToString("N")[..8], AppRole.Editor);
        var target = await app.TargetAsync(new CsvFormat());
        await app.WithDbAsync(async db =>
        {
            var one = db.Targets.Single(x => x.Key == target);
            one.Fields = one.Fields with { Rows = [.. one.Fields.Rows.Select(row => row with { Field = row.Field with { Required = row.Field.Id == "sku" } })] };
            return await db.SaveChangesAsync();
        });
        return (person, await app.BeginAsync(person, target, "Falkner " + person.Id, Columns + rows));
    }

    /// <summary>Asks something else of the price.</summary>
    public static async Task PriceAsync(this TestApp app, long draft, Func<TargetField, TargetField> change) =>
        await app.PriceOfAsync((await app.WithDbAsync(db => db.Drafts.SingleAsync(x => x.Id == draft))).Content.Target, change);

    /// <param name="key">The key of the target.</param>
    public static Task PriceOfAsync(this TestApp app, string key, Func<TargetField, TargetField> change) => app.WithDbAsync(async db =>
    {
        var target = db.Targets.Single(x => x.Key == key);
        target.Fields = target.Fields with { Rows = [.. target.Fields.Rows.Select(row => row.Field.Id == "price" ? row with { Field = change(row.Field) } : row)] };
        return await db.SaveChangesAsync();
    });

    /// <summary>What was found in a field, with what helps.</summary>
    public static async Task<AdvisedFinding> FoundAsync(this TestApp app, Person person, long draft, string field, ProblemCode code) =>
        Assert.Single((await app.CountedAsync(person, draft, new BenchPlace(BenchStation.Fields, field))).Field!.Findings, one => one.Finding.Code == code);

    /// <summary>Every advice with the names of its steps or its rule. A question mark says that the person still has to fill something in.</summary>
    public static string Names(this AdvisedFinding found) => string.Join('|', found.Advice.Select(Name));

    private static string Name(Advice advice) => advice.Rule?.GetType().Name ?? (advice.Step is null ? advice.Place.ToString()
        : string.Join(',', advice.More.Prepend(advice.Step).Select(step => step.GetType().Name).Distinct()) + (advice.Solves ? "" : "?"));
}
