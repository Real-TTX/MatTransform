using MatTransform.Core;
using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>
/// What helps with a finding in a field. A step or a rule is only offered when it was tried with the rows of the file (<see cref="SolutionTrial"/>): the finding is gone, nothing new is
/// wrong, and no other value has changed.
/// </summary>
internal static class Solutions
{
    private const int Most = 2;
    private const int MostWords = 5;

    public static AdvisedFinding Of(BenchSource source, string field, CountedFinding finding)
    {
        var trial = new Lazy<SolutionTrial>(() => new SolutionTrial(source, field, finding));
        if (finding is { Code: ProblemCode.Missing, Blocks: true } && finding.FirstRows.Select(source.Find).OfType<SourceRow>().All(IsHeading))
        {
            return new AdvisedFinding(finding, [.. Tried(Rules(source, field, finding))], IsHeading: true);
        }

        var steps = ProfileEdit.StepsOf(source.Draft.Content, field);
        var solved = Tried(Steps(steps, finding).Concat(Rules(source, field, finding)));
        solved = solved.Count > 0 ? solved : Tried(Together(finding));
        return new AdvisedFinding(finding, [.. solved.Concat(solved.Count > 0 ? [] : Settings(steps, trial.Value)).Concat(Forms(source, steps, finding)).Concat(Places(finding.Code)).Take(Most)]);

        List<Advice> Tried(IEnumerable<Advice> all) => [.. all.Select(trial.Value.Try).OfType<Advice>().DistinctBy(advice => advice.Id).Take(Most)];
    }

    /// <summary>A heading fills one cell, or a few of many.</summary>
    private static bool IsHeading(SourceRow row) => row.Cells.Count(cell => !cell.IsBlank) is var filled && (filled < 2 || filled * 4 <= row.Cells.Count);

    /// <summary>Steps that need nothing more to be filled in.</summary>
    private static IEnumerable<Advice> Steps(IReadOnlyList<Step> there, CountedFinding finding)
    {
        return finding.Code switch
        {
            ProblemCode.NotANumber or ProblemCode.NumberUnclear => [new(AdvicePlace.Step, new FirstNumber()), .. Words(finding)],
            ProblemCode.EnglishNumber => [Number(NumberStyle.English)],
            ProblemCode.GermanNumber => [Number(NumberStyle.German)],
            ProblemCode.NumberUnsure => [Number(NumberStyle.German), Number(NumberStyle.English)],
            ProblemCode.NotWhole => [new(AdvicePlace.Step, new RoundTo(0))],
            ProblemCode.NotADate => [.. Words(finding), .. Enum.GetValues<DateStyle>().Select(Date)],
            ProblemCode.DateUnsure => [.. Enum.GetValues<DateStyle>().Select(Date)],
            ProblemCode.NotAGtin or ProblemCode.GtinCheckDigit => [new(AdvicePlace.Step, new EmptyWhenGtinWrong())],
            _ => [],
        };

        // a step that reads the numbers in the wrong way is put right, and gets no second one beside it
        Advice Number(NumberStyle style) => new(AdvicePlace.Step, new ReadNumber(style), KeyOf<ReadNumber>(there));

        Advice Date(DateStyle style) => new(AdvicePlace.Step, new ReadDate(style), KeyOf<ReadDate>(there));
    }

    /// <summary>Empties the cells with the words that were found.</summary>
    private static IEnumerable<Advice> Words(CountedFinding finding)
    {
        var words = finding.HasMore ? [] : finding.Values.Where(value => !value.Text.Any(char.IsDigit)).Select(value => (Step)new EmptyWhen(value.Text)).ToList();
        return words.Count is > 0 and <= MostWords ? [new Advice(AdvicePlace.Step, words[0]) { More = [.. words.Skip(1)] }] : [];
    }

    /// <summary>For a column with words and with numbers that have something around them.</summary>
    private static IEnumerable<Advice> Together(CountedFinding finding) =>
        finding.Code is ProblemCode.NotANumber or ProblemCode.NumberUnclear ? Words(finding).Select(advice => advice with { More = [.. advice.More, new FirstNumber()] }) : [];

    /// <summary>Rules that leave the rows out. They look at the column, because a field with an error holds nothing. So they are only for a field that has its value from this column alone.</summary>
    private static IEnumerable<Advice> Rules(BenchSource source, string field, CountedFinding finding)
    {
        var steps = source.Input.StepsOf(field).ToList();
        if (source.ColumnOf(field) is not { } column || steps.Exists(step => step is WhenEmptyColumn or AppendColumn))
        {
            return [];
        }

        return finding switch
        {
            { Code: ProblemCode.NotANumber or ProblemCode.NumberUnclear or ProblemCode.NotADate, HasMore: false, Values: [var only] } => [Drop(Comparison.Is, only.Text)],
            { Code: ProblemCode.Missing, Blocks: true } => [Drop(Comparison.IsEmpty)],
            { Code: ProblemCode.BelowMinimum, Limit: { } limit } when IsAsInColumn() => [Drop(Comparison.IsLess, Number(limit))],
            { Code: ProblemCode.AboveMaximum, Limit: { } limit } when IsAsInColumn() => [Drop(Comparison.IsGreater, Number(limit))],
            _ => [],
        };

        // a price that is divided by ten lies below the limit only afterwards
        bool IsAsInColumn() => steps.TrueForAll(step => step is ReadNumber or TidySpaces or EmptyWhen or WhenEmpty);

        static string Number(decimal limit) => EngineText.Number(Languages.German, limit)!;

        Advice Drop(Comparison comparison, string value = "") => new(AdvicePlace.Step) { Rule = new DropWhen(new Condition(column, comparison, value)) };
    }

    /// <summary>The step in which it goes wrong, when there is something to set in it.</summary>
    private static IEnumerable<Advice> Settings(IReadOnlyList<Step> there, SolutionTrial trial) =>
        trial.Cause() is { } step and not SavedSteps && !StepCatalog.Of(step).Ready && there.Index().FirstOrDefault(one => ReferenceEquals(one.Item, step)) is { Item: not null } found
            ? [new Advice(AdvicePlace.Step, step, StepKeys.Of(there)[found.Index])]
            : [];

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
                yield return KeyOf<Translate>(there) is { } key ? new Advice(AdvicePlace.Step, new Translate([.. ((Translate)there[StepKeys.Find(there, key)]).Words, .. words]), key) : new Advice(AdvicePlace.Step, new Translate([.. words]));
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

    /// <summary>The key of the last step of this kind that runs.</summary>
    private static string? KeyOf<T>(IReadOnlyList<Step> there)
        where T : Step => there.Zip(StepKeys.Of(there)).Where(one => one.First is T { Off: false }).Select(one => one.Second).LastOrDefault();
}
