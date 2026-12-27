using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Writing;

namespace MatTransform.Core.Deliveries;

/// <summary>A file that comes out, with what it is called.</summary>
public sealed record RunOutput(string Key, string Name, Output Output);

/// <summary>Everything that turns a file into articles, taken together at one moment. With it a result can be explained later, whatever has become of the target and its rules.</summary>
/// <param name="Profile">With the time zone of the installation and without fields that are gone.</param>
/// <param name="Rules">The saved rules that the profile names, by their key.</param>
/// <param name="GoneFields">Fields that had a mapping and are no longer there.</param>
public sealed record RunInput(Profile Profile, IReadOnlyList<TargetField> Fields, IReadOnlyDictionary<string, RuleContent> Rules, IReadOnlyDictionary<string, string> RuleNames, IReadOnlyList<RunOutput> Outputs,
    IReadOnlyList<string> GoneFields)
{
    /// <summary>The prices that an article normally has, in the order of the target. Those of the tiers are not among them: most articles have none.</summary>
    public IReadOnlyList<string> Prices { get; init; } = [];

    /// <summary>The same for everything that gives the same values. Neither the name of a field counts nor the order in which the fields were mapped.</summary>
    public string InputHash() => EngineJson.HashOf(new { Profile = Profile with { Fields = [.. Profile.Fields.OrderBy(field => field.FieldId, StringComparer.Ordinal)] }, Rules, Fields = Fields.Select(field => new { field.Id, field.Type, field.Required, field.Minimum, field.Maximum }) });

    /// <summary>The same for everything that gives files that look the same.</summary>
    public string OutputHash() => EngineJson.HashOf(new { Outputs, Fields = Fields.Select(field => new { field.Id, field.TechnicalName }) });

    /// <summary>What somebody has looked at when they say that it may go out. With another one by now they have not.</summary>
    public string Seen() => InputHash() + OutputHash();

    /// <summary>Whether the field stands in one of the files.</summary>
    public bool Carries(string field) => Outputs.Any(output => Carries(output.Output, field));

    /// <summary>
    /// What is worth a word. A missing price is, when its field stands in one of the files. When nobody has mapped the field that counts for the first price only: a supplier who names no
    /// list price would get the same hint with every list.
    /// </summary>
    public IReadOnlyList<CountedFinding> Relevant(IEnumerable<CountedFinding> findings)
    {
        var prices = Prices.Where(Carries).ToList();
        prices.RemoveAll(price => price != prices[0] && !Profile.Fields.Any(field => field.FieldId == price && ProfileEdit.IsFilled(field)));
        return [.. findings.Where(finding => !finding.IsWithoutPrice || prices.Contains(finding.Field!))];
    }

    /// <summary>Signs that one of the files cannot hold and that are replaced there.</summary>
    /// <param name="signs">Those that stand in each field.</param>
    public string Replaced(IReadOnlyDictionary<string, string> signs) => string.Concat(Outputs
        .SelectMany(output => OutputWriter.Unknown(output.Output.Format, signs.Where(one => Carries(output.Output, one.Key)).SelectMany(one => one.Value.EnumerateRunes()))).Distinct().Order());

    /// <summary>Outputs that would stop at the first row. Nothing is read for that.</summary>
    public IReadOnlyList<BrokenOutput> Broken()
    {
        var broken = new List<BrokenOutput>();
        foreach (var output in Outputs)
        {
            try
            {
                OutputWriter.Write(Stream.Null, output.Output, Fields, []);
            }
            catch (OutputException ex)
            {
                broken.Add(new BrokenOutput(output.Name, ex.Problem, ex.Detail ?? ""));
            }
        }

        return broken;
    }

    /// <summary>The run over a table. Several may work on one table, as long as only one of them reads the file.</summary>
    public Transformation On(SourceTable table) => new(table, Fields, Profile, Library());

    /// <summary>The shared steps alone, to see what they change: the fields hold what comes out of them and nothing is read as a number.</summary>
    public Transformation SharedOn(SourceTable table)
    {
        var fields = Fields.Where(field => Profile.SharedForAllFields || field.Type is FieldType.Text or FieldType.Gtin).Select(field => new TargetField(field.Id, field.Name, field.TechnicalName, FieldType.Text)).ToList();
        var ids = fields.Select(field => field.Id).ToHashSet(StringComparer.Ordinal);
        var mappings = Profile.Fields.Where(mapping => mapping.Column is not null && ids.Contains(mapping.FieldId)).Select(mapping => mapping with { Steps = [] });
        return new Transformation(table, fields, Profile with { Fields = [.. mappings], RowRules = [], ResultRules = [], SharedForAllFields = true }, Library());
    }

    private static bool Carries(Output output, string field) => output.AllOtherFields || output.Fields.Contains(field);

    private RuleLibrary Library() => new()
    {
        Steps = Rules.Where(rule => rule.Value.Steps is not null).ToDictionary(rule => rule.Key, rule => rule.Value.Steps!, StringComparer.Ordinal),
        Rows = Rules.Where(rule => rule.Value.Row is not null).ToDictionary(rule => rule.Key, rule => rule.Value.Row!, StringComparer.Ordinal),
    };
}
