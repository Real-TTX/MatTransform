using MatTransform.Core.Documents;
using MatTransform.Core.Rules;
using MatTransform.Core.Seed;
using MatTransform.Core.Targets;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Services.Targets;

/// <summary>What lies in the database for years comes back as it was.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class StoredDocumentTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task Every_step_and_every_rule_survives_the_database()
    {
        var contents = Examples.Steps.Select(step => new RuleContent([step])).Concat(Examples.Rules.Select(rule => new RuleContent(Row: rule))).Append(new RuleContent(Examples.Steps)).ToList();
        await app.WithDbAsync(db =>
        {
            db.Rules.AddRange(contents.Select((content, place) => new SavedRule { Name = $"{place}", NameKey = $"{place}", Content = content }));
            return db.SaveChangesAsync();
        });
        var stored = await app.WithDbAsync(db => db.Rules.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Content).ToListAsync());
        Assert.Equal(contents.Select(EngineJson.Write), stored.Select(EngineJson.Write));
    }

    [DbFact]
    public async Task Every_format_and_the_whole_target_survive_the_database()
    {
        var target = SampleTarget.Target("en");
        (target.Key, target.NameKey) = (Keys.New(), "another");
        var contents = Examples.Formats.SelectMany(format => new[] { new Output("a", format), new Output("b", format) { Fields = ["sku", "name"], AllOtherFields = true, FileName = "{datei}" } }).ToList();
        await app.WithDbAsync(async db =>
        {
            db.Targets.Add(target);
            await db.SaveChangesAsync();
            db.Outputs.AddRange(contents.Select((content, place) => new TargetOutput { TargetId = target.Id, Name = $"{place}", NameKey = $"{place}", Content = content }));
            return await db.SaveChangesAsync();
        });
        var stored = await app.WithDbAsync(db => db.Targets.AsNoTracking().SingleAsync(x => x.Id == target.Id));
        Assert.Equal((EngineJson.Write(target.Fields), EngineJson.Write(target.Words), 1), (EngineJson.Write(stored.Fields), EngineJson.Write(stored.Words), stored.Format));
        Assert.Equal(contents.Select(EngineJson.Write), (await app.WithDbAsync(db => db.Outputs.AsNoTracking().Where(x => x.TargetId == target.Id).OrderBy(x => x.Id).Select(x => x.Content).ToListAsync())).Select(EngineJson.Write));
    }
}
