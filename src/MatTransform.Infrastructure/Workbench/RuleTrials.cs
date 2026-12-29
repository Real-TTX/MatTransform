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
    private const int MostLines = 4;
    private const int MostOthers = 3;
    private const int MostValues = 6;
    private const int MostKinds = 2000;

    /// <param name="input">With the rule in its place.</param>
    /// <param name="rows">The first rows of the table, or all of them.</param>
    public static TriedRule Run(SourceTable table, RunInput input, RulePlace place, IEnumerable<SourceRow> rows)
    {
        var rule = input.Meant(input.RuleAt(place)!)!;
        var names = rule.Names();
        var isForRows = place.Stage == Stage.Rows;
        var places = names.Select(name => PlaceOf(table, input, place, name)).ToList();
        if (places.Count == 0 || places.Contains(-1))
        {
            return new TriedRule(rule, new RuleTally(place.Stage, place.Rule, 0, 0, []), AreAll: false, 0, [], []) { Missing = names.Where((_, at) => places[at] < 0).FirstOrDefault() };
        }

        var run = input.On(table);
        var isChange = rule.Effect() == RuleEffect.Changes;
        var without = isChange && !isForRows ? Without(input, place).On(table) : null;
        var (hit, original, filled) = (false, (SourceRow?)null, new HashSet<int>());
        var found = new List<(ResultRow Before, ResultRow? After, int? Instead)>();
        var report = new RunReport { RuleHit = (_, stage, at) => hit |= stage == place.Stage && at == place.Rule };
        report.LeftOut = (row, by) =>
        {
            See(row);
            if (hit && by == place)
            {
                Note(row, null, report.StaysInstead);
            }

            hit = false;
        };
        foreach (var row in run.Rows(Watched(), report))
        {
            See(row);
            if (hit)
            {
                Note(isChange ? Before(row) : row, isChange ? row : null, null);
            }

            hit = false;
        }

        var stay = found.Select(one => one.Instead).OfType<int>().ToHashSet() is { Count: > 0 } numbers ? Find(run, rows, numbers) : [];
        places.AddRange(found.Where(one => one.Instead is { } other && stay.ContainsKey(other)).SelectMany(one => Differing(one.Before, stay[one.Instead!.Value])).Distinct().Except(places).Take(MostOthers).ToList());
        var title = FieldViews.TitleOf(table, input, isForRows ? places[0] : ProfileEdit.ColumnOf(input.Profile, names[0]) is { } column ? table.IndexOf(column) : -1);
        var (done, first) = (report.Of(place.Stage, place.Rule), found.Select(one => one.Before.Number).ToList());
        return new TriedRule(rule, new RuleTally(place.Stage, place.Rule, done.Hits, rule.Effect() is RuleEffect.Drops or RuleEffect.Keeps ? done.Hits : 0, first, done.Reached, done.Ignored, done.Lost), report.Read >= table.RowCount,
            report.Findings.Where(finding => finding.Stage == place.Stage && finding.Rule == place.Rule && finding.Code == ProblemCode.NotComparable).Sum(finding => finding.Rows),
            [.. places.Select(Column)],
            [.. found.Select(one => Line(one.Before, one.After, one.Instead is { } other ? stay.GetValueOrDefault(other) : null))])
        {
            Empty = rule is ReportHigher && places.Exists(at => !filled.Contains(at)) ? Column(places.FindLast(at => !filled.Contains(at))) : null, // what the others are compared with comes last
        };

        IEnumerable<SourceRow> Watched()
        {
            foreach (var row in rows)
            {
                original = row;
                yield return row;
            }
        }

        RuleColumn Column(int at) => isForRows ? new RuleColumn(table.Columns[at].Name, null, IsNamed: true) : new RuleColumn(input.Fields[at].Name, input.Fields[at], IsNamed: true);

        void See(ResultRow row)
        {
            if (rule is ReportHigher && filled.Count < places.Count)
            {
                filled.UnionWith(places.Where(at => !CellOf(row, at).IsBlank));
            }
        }

        // a filled cell was empty in the file, and the order of the tiers was the one that comes when the rule is switched off
        ResultRow Before(ResultRow row) => found.Count >= MostLines ? row : without is null ? row with { Source = original! } : without.Rows([row.Source]).FirstOrDefault() ?? row;

        void Note(ResultRow row, ResultRow? after, int? instead)
        {
            if (found.Count < MostLines)
            {
                found.Add((row, after, instead));
            }
        }

        IEnumerable<int> Differing(ResultRow one, ResultRow other) => Enumerable.Range(0, isForRows ? table.Columns.Count : input.Fields.Count).Where(at => CellOf(one, at) != CellOf(other, at));

        Value CellOf(ResultRow row, int at) => isForRows ? row.Source.Cells[at] : row.Values.ElementAtOrDefault(at);

        TriedRow Line(ResultRow row, ResultRow? after, ResultRow? instead) => new(row.Number, TitleOf(row), Cells(row), after is null ? null : Cells(after), instead is null ? null : Line(instead, null, null));

        IReadOnlyList<Value> Cells(ResultRow row) => [.. places.Select(at => CellOf(row, at))];

        // a heading between the articles stands in any one cell
        Value TitleOf(ResultRow row) => title is { } at && !row.Source.Cells[at].IsBlank ? row.Source.Cells[at] : row.Source.Cells.Where((cell, cellAt) => !cell.IsBlank && !(isForRows && places.Contains(cellAt))).FirstOrDefault(Value.Empty);
    }

    /// <summary>What stands most often in a column or a field when a rule looks at it, for somebody who has to say what it should look for. None when all values are different.</summary>
    /// <param name="input">With a rule in its place that leaves out every row with a value there.</param>
    /// <param name="rows">The first rows of the table, or all of them.</param>
    public static IReadOnlyList<RuleValue> Values(SourceTable table, RunInput input, RulePlace place, IEnumerable<SourceRow> rows)
    {
        var at = PlaceOf(table, input, place, input.RuleAt(place)!.Names()[0]);
        if (at < 0)
        {
            return [];
        }

        var counts = new Dictionary<Value, int>();
        var report = new RunReport
        {
            LeftOut = (row, by) =>
            {
                var value = place.Stage == Stage.Rows ? row.Source.Cells[at] : row.Values.ElementAtOrDefault(at);
                if (by == place && value.Kind is ValueKind.Text or ValueKind.Number && (counts.ContainsKey(value) || counts.Count < MostKinds))
                {
                    counts[value] = counts.GetValueOrDefault(value) + 1;
                }
            },
        };
        foreach (var _ in input.On(table).Rows(rows, report))
        {
        }

        return [.. counts.Where(one => one.Value > 1).OrderByDescending(one => one.Value).ThenBy(one => one.Key.AsText(), StringComparer.OrdinalIgnoreCase).Take(MostValues).Select(one => new RuleValue(one.Key, one.Value))];
    }

    private static int PlaceOf(SourceTable table, RunInput input, RulePlace place, string name) =>
        place.Stage == Stage.Rows ? table.IndexOf(name) : input.Fields.Index().Where(field => field.Item.Id == name).Select(field => field.Index).DefaultIfEmpty(-1).First();

    /// <summary>These rows as the rules have made them, whether they go out in the end or not.</summary>
    private static Dictionary<int, ResultRow> Find(Transformation run, IEnumerable<SourceRow> rows, HashSet<int> numbers)
    {
        var found = new Dictionary<int, ResultRow>();
        foreach (var row in run.Rows(rows, new RunReport { LeftOut = (row, _) => Take(row) }))
        {
            Take(row);
            if (found.Count == numbers.Count)
            {
                break;
            }
        }

        return found;

        void Take(ResultRow row)
        {
            if (numbers.Contains(row.Number))
            {
                found[row.Number] = row;
            }
        }
    }

    /// <summary>The same with a rule for the result switched off.</summary>
    private static RunInput Without(RunInput input, RulePlace place) =>
        input with { Profile = input.Profile with { ResultRules = [.. input.Profile.ResultRules.Select((rule, at) => at == place.Rule ? rule with { Off = true } : rule)] } };
}
