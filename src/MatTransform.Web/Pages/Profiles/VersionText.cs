using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;
using MatTransform.Web.Pages.Workbench;
using MatUi.Razor;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>What a version of a profile does, in words, part by part.</summary>
public sealed class VersionText(ProfileContent content, VersionWords words)
{
    private readonly Profile _profile = content.Profile;

    private static string Language => PageTexts.Language;

    /// <summary>The name of a part: that of the field, or what the workbench calls it.</summary>
    public static string NameOf(VersionChange change, params VersionWords[] words)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change.Part == VersionPart.Field
            ? words.Select(one => one.Fields.Find(change.Field!)?.Field.Name ?? one.Fields.Gone.FirstOrDefault(gone => gone.Id == change.Field)?.Name).FirstOrDefault(name => !string.IsNullOrEmpty(name)) ?? T("Profiles.Field.Gone")
            : T("Profiles.Part." + change.Part);
    }

    /// <summary>What this version does there.</summary>
    public string Of(VersionChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change.Part switch
        {
            VersionPart.Reading => Reading,
            VersionPart.Field => Field(change.Field!),
            VersionPart.AllFields => AllFields,
            VersionPart.RowRules => Rules(Stage.Rows),
            VersionPart.ResultRules => Rules(Stage.Result),
            VersionPart.Outputs => Outputs,
            _ => NextTime,
        };
    }

    /// <summary>"Kind of file: Excel, sheet: Prices". What nobody has set is recognised in every file anew.</summary>
    public string Reading
    {
        get
        {
            var (set, parts) = (_profile.Reading, new List<string>());
            Add("Bench.Kind", set.Kind is { } kind ? EngineText.Of(Language, kind) : null);
            Add(set.Kind is FileKind.Json or FileKind.Xml ? "Bench.List." + set.Kind : "Bench.List.Excel", set.List);
            Add("Bench.HeaderRow", set.HeaderRow is { } row ? row == 0 ? T("Bench.NoHeader") : UiHtml.Number(row) : null);
            Add("Bench.Delimiter", set.Delimiter is { } delimiter ? ReadingChoices.NameOf(delimiter) : null);
            Add("Bench.Encoding", set.Encoding is { } encoding ? EngineText.Of(Language, encoding) : null);
            Add("Bench.NumbersHead", _profile.Numbers is { } numbers ? EngineText.Of(Language, numbers) : null);
            Add("Bench.DatesHead", _profile.Dates is { } dates ? EngineText.Of(Language, dates) : null);
            Add("Profiles.Known", content.KnownLists.Count > 0 ? string.Join(", ", content.KnownLists) : null);
            return parts.Count == 0 ? T("Bench.Recognised") : string.Join(", ", parts);

            void Add(string name, string? value)
            {
                if (value is not null)
                {
                    parts.Add(T("Finding.Field", T(name), value));
                }
            }
        }
    }

    /// <summary>"“Dealer price”, remove “€”, read number".</summary>
    public string Field(string id)
    {
        if (_profile.Fields.FirstOrDefault(one => one.FieldId == id) is not { } mapping || (!ProfileEdit.IsFilled(mapping) && mapping.Steps.Count + mapping.WithoutShared.Count == 0))
        {
            return T(words.Fields.Find(id) is null ? "Profiles.Field.None" : "Bench.StaysEmpty");
        }

        var type = words.Fields.Find(id)?.Field.Type;
        var parts = mapping.Steps.Select(step => Line(step, type)).Concat(_profile.SharedSteps.Where(shared => mapping.WithoutShared.Contains(shared.Id)).Select(shared => T("Profiles.Without", Line(shared.Step, null))));
        return string.Join(", ", mapping.Column is { } column ? parts.Prepend(T("Question.Column", PageTexts.ColumnOf(column))) : parts);
    }

    public string AllFields => _profile.SharedSteps.Count == 0 ? T("Profiles.NoStep")
        : T("Finding.Field", T(_profile.SharedForAllFields ? "Bench.Reach.All" : "Bench.Reach.Text"), string.Join(", ", _profile.SharedSteps.Select(shared => Line(shared.Step, null))));

    /// <summary>The rules for the rows or for the result, one sentence each.</summary>
    public string Rules(Stage stage)
    {
        var rules = stage == Stage.Rows ? _profile.RowRules : _profile.ResultRules;
        var terms = new RuleTerms(RuleTerms.Of([.. words.Fields.Rows.Select(row => row.Field)], words.Fields.Gone), words.Rules.ToDictionary(rule => rule.Key, rule => rule.Value.Name), PageTexts.ColumnOf);
        return rules.Count == 0 ? T("Profiles.NoRule") : string.Join(". ", rules.Select(rule => Off(terms.Sentence(Language, stage, rule), rule.Off))) + ".";
    }

    /// <summary>"Webshop: price list, archive".</summary>
    public string Outputs => T("Finding.Field", words.Target ?? T("Profiles.TargetGone"), content.Outputs.Count == 0 ? T("Profiles.NoOutput") : string.Join(", ", content.Outputs.Select(key => words.Outputs.GetValueOrDefault(key) ?? T("Profiles.OutputGone"))));

    public string NextTime => T(content.AlwaysAsk ? "Bench.NextTime.Ask" : "Bench.NextTime.Go");

    private string Line(Step step, FieldType? type) => Off(BenchText.Line(step, words.Rules, type), step.Off);

    private static string Off(string text, bool isOff) => isOff ? T("Profiles.Off", text) : text;

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);
}
