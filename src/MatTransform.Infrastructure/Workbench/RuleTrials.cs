using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>Tries a rule for whole rows with rows of a file, where it stands or would stand.</summary>
internal static class RuleTrials
{
    private const int Most = 4;

    /// <param name="input">With the rule in its place.</param>
    /// <param name="rows">The first rows of the table, or all of them.</param>
    public static TriedRule Run(SourceTable table, RunInput input, RulePlace place, IEnumerable<SourceRow> rows)
    {
        var rule = input.Meant(input.RuleAt(place)!)!;
        var run = input.On(table);
        var names = rule.Names();
        var isForRows = place.Stage == Stage.Rows;
        var places = names.Select(name => isForRows ? table.IndexOf(name) : input.Fields.Index().Where(field => field.Item.Id == name).Select(field => field.Index).DefaultIfEmpty(-1).First()).ToList();
        if (places.Count == 0 || places.Contains(-1))
        {
            return new TriedRule(rule.Effect(), 0, AreAll: false, 0, 0, [], []); // a column that is not there: its form says so
        }

        // what the rule looks at stands beside it already
        var title = FieldViews.TitleOf(table, input, isForRows ? places[0] : ProfileEdit.ColumnOf(input.Profile, names[0]) is { } column ? table.IndexOf(column) : -1);
        var isChange = rule.Effect() == RuleEffect.Changes;
        var without = isChange && !isForRows ? Without(input, place).On(table) : null;
        var (hit, found, original) = (false, new List<TriedRow>(), (SourceRow?)null);
        var report = new RunReport
        {
            RuleHit = (_, stage, at) => hit |= stage == place.Stage && at == place.Rule,
            LeftOut = (row, by) =>
            {
                if (hit && by == place)
                {
                    Note(row, null);
                }

                hit = false;
            },
        };
        foreach (var row in run.Rows(Watched(), report))
        {
            if (hit && found.Count < Most)
            {
                Note(isChange ? Before(row) : row, isChange ? row : null);
            }

            hit = false;
        }

        var unsure = report.Findings.Where(finding => finding.Stage == place.Stage && finding.Rule == place.Rule && finding.Code == ProblemCode.NotComparable).Sum(finding => finding.Rows);
        return new TriedRule(rule.Effect(), report.Read, report.Read >= table.RowCount, report.HitsOf(place.Stage, place.Rule), unsure,
            [.. names.Select((name, at) => new RuleColumn(isForRows ? name : input.Fields[places[at]].Name, isForRows ? null : input.Fields[places[at]], IsNamed: true))], found, rule is DropRepeated && !isForRows ? report.HeldBack : 0);

        IEnumerable<SourceRow> Watched()
        {
            foreach (var row in rows)
            {
                original = row;
                yield return row;
            }
        }

        // a filled cell was empty in the file, and the order of the tiers was the one that comes when the rule is switched off
        ResultRow Before(ResultRow row) => without is null ? row with { Source = original! } : without.Rows([row.Source]).FirstOrDefault() ?? row;

        void Note(ResultRow row, ResultRow? after)
        {
            if (found.Count < Most)
            {
                found.Add(new TriedRow(row.Number, TitleOf(row), Cells(row), after is null ? null : Cells(after)));
            }
        }

        IReadOnlyList<Value> Cells(ResultRow row) => [.. places.Select(at => isForRows ? row.Source.Cells[at] : row.Values[at])];

        Value TitleOf(ResultRow row) => title is { } at ? row.Source.Cells[at] : Value.Empty;
    }

    /// <summary>The same with a rule for the result switched off.</summary>
    private static RunInput Without(RunInput input, RulePlace place) =>
        input with { Profile = input.Profile with { ResultRules = [.. input.Profile.ResultRules.Select((rule, at) => at == place.Rule ? rule with { Off = true } : rule)] } };
}
