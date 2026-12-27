using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>What helps with an error in a field. A step is only proposed when it has solved the error in one of the rows: each is tried with the engine before anybody reads of it.</summary>
internal static class Remedies
{
    private const int Most = 2;
    private const int MostWords = 5;

    public static AdvisedFinding Of(BenchSource source, string field, CountedFinding finding)
    {
        if (finding is { Code: ProblemCode.Missing, Blocks: true } && finding.FirstRows.Select(source.Find).OfType<Engine.Reading.SourceRow>().All(IsHeading))
        {
            return new AdvisedFinding(finding, [], IsHeading: true);
        }

        var content = new ProfileContent(source.Input.Profile, "", []);
        var steps = Steps(ProfileEdit.StepsOf(content, field), finding).Where(advice => Helps(source, content, field, finding, advice)).Concat(Forms(source, ProfileEdit.StepsOf(content, field), finding));
        return new AdvisedFinding(finding, [.. steps.Concat(Places(finding.Code)).Take(Most)]);
    }

    /// <summary>A heading fills one cell, or a few of many.</summary>
    private static bool IsHeading(Engine.Reading.SourceRow row) => row.Cells.Count(cell => !cell.IsBlank) is var filled && (filled < 2 || filled * 4 <= row.Cells.Count);

    /// <summary>Steps that need nothing more to be filled in.</summary>
    private static IEnumerable<Advice> Steps(IReadOnlyList<Step> there, CountedFinding finding)
    {
        IEnumerable<Step> steps = finding.Code switch
        {
            ProblemCode.NotANumber or ProblemCode.NumberUnclear => [new FirstNumber(), .. Words()],
            ProblemCode.EnglishNumber => [new ReadNumber(NumberStyle.English)],
            ProblemCode.GermanNumber => [new ReadNumber(NumberStyle.German)],
            ProblemCode.NotWhole => [new RoundTo(0)],
            ProblemCode.NotADate => [.. Enum.GetValues<DateStyle>().Select(style => new ReadDate(style)), .. Words()],
            ProblemCode.NotAGtin or ProblemCode.GtinCheckDigit => [new EmptyWhenGtinWrong()],
            _ => [],
        };
        return steps.Where(step => !there.Contains(step)).Select(step => new Advice(AdvicePlace.Step, step));

        IEnumerable<Step> Words() => finding.Values.Where(value => !value.Text.Any(char.IsDigit)).Take(MostWords).Select(value => new EmptyWhen(value.Text));
    }

    /// <summary>Steps in which the person still has to say something.</summary>
    private static IEnumerable<Advice> Forms(BenchSource source, IReadOnlyList<Step> there, CountedFinding finding)
    {
        var keys = StepKeys.Of(there);
        switch (finding.Code)
        {
            case ProblemCode.Missing when finding.Blocks && !there.Any(step => step is WhenEmpty or FixedValue):
                yield return new Advice(AdvicePlace.Step, new WhenEmpty(""));
                break;
            case ProblemCode.NotYesNo:
                var words = finding.Values.Take(MostWords).Select(value => new WordPair(value.Text, ""));
                var at = there.Index().Where(one => one.Item is Translate { Off: false }).Select(one => one.Index).DefaultIfEmpty(-1).Last();
                yield return at < 0 ? new Advice(AdvicePlace.Step, new Translate([.. words])) : new Advice(AdvicePlace.Step, new Translate([.. ((Translate)there[at]).Words, .. words]), keys[at]);
                break;
            case ProblemCode.RuleMissing:
                foreach (var (place, step) in there.Index().Where(one => one.Item is SavedSteps saved && !source.Input.Rules.ContainsKey(saved.Name)))
                {
                    yield return new Advice(AdvicePlace.Step, step, keys[place]);
                }

                break;
        }
    }

    private static IEnumerable<Advice> Places(ProblemCode code) => code switch
    {
        ProblemCode.NumberUnsure or ProblemCode.DateUnsure or ProblemCode.TimeZoneIgnored or ProblemCode.TooManyCells => [new Advice(AdvicePlace.Reading)],
        ProblemCode.NotWhole or ProblemCode.Rounded or ProblemCode.RoundsToZero or ProblemCode.BelowMinimum or ProblemCode.AboveMaximum => [new Advice(AdvicePlace.Target)],
        _ => [],
    };

    private static bool Helps(BenchSource source, ProfileContent content, string field, CountedFinding finding, Advice advice)
    {
        var profile = ProfileEdit.AddStep(content, field, advice.Step!, out _).Profile;
        var (before, after) = (Problems(source.Input), Problems(source.Input with { Profile = profile }));
        return before.Any(row => row.Value.Contains(finding.Code) && after.TryGetValue(row.Key, out var left) && left.Count == 0);

        Dictionary<int, List<ProblemCode>> Problems(Core.Deliveries.RunInput input) =>
            source.Look(input.On).Rows(finding.FirstRows.Select(source.Find).OfType<Engine.Reading.SourceRow>()).ToDictionary(row => row.Number, row => FieldViews.Of(row, field).Select(problem => problem.Code).ToList());
    }
}
