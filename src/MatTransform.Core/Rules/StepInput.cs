using System.ComponentModel.DataAnnotations;
using MatTransform.Core.Documents;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Rules;

/// <summary>The form of a step, as it was typed. Every kind uses some of the fields.</summary>
public sealed record StepInput
{
    private const int MostCut = 100;
    private const int MostPlaces = 10;

    /// <summary>The name of the kind: RemoveText.</summary>
    public string? Kind { get; init; }

    /// <summary>A blank is a text too, and a form would make nothing of it.</summary>
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? Text { get; init; }

    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? With { get; init; }
    public Side Side { get; init; }
    public string? Count { get; init; }
    public LetterCase Case { get; init; }
    public Calculation Calculation { get; init; }
    public string? By { get; init; }
    public string? Places { get; init; }
    public string? Minimum { get; init; }
    public string? Maximum { get; init; }
    public NumberStyle Numbers { get; init; }
    public DateStyle Dates { get; init; }

    /// <summary>The word list: what stands there, and in the same place of <see cref="To"/> what it becomes.</summary>
    public IReadOnlyList<string?> From { get; init; } = [];
    public IReadOnlyList<string?> To { get; init; } = [];

    /// <summary>Fills the form.</summary>
    public static StepInput Of(string language, Step step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var form = new StepInput { Kind = step.GetType().Name };
        return step switch
        {
            RemoveText x => form with { Text = x.Text },
            CutOff x => form with { Side = x.Side, Count = EngineText.Number(language, x.Count) },
            ReplaceText x => form with { Text = x.Find, With = x.With },
            ChangeCase x => form with { Case = x.Case },
            PutInFront x => form with { Text = x.Text },
            Translate x => form with { From = [.. x.Words.Select(pair => pair.From)], To = [.. x.Words.Select(pair => pair.To)] },
            ReadNumber x => form with { Numbers = x.Style },
            Calculate x => form with { Calculation = x.Calculation, By = EngineText.Number(language, x.By) },
            RoundTo x => form with { Places = EngineText.Number(language, x.Places) },
            KeepBetween x => form with { Minimum = EngineText.Number(language, x.Minimum), Maximum = EngineText.Number(language, x.Maximum) },
            ReadDate x => form with { Dates = x.Style },
            EmptyWhen x => form with { Text = x.Text },
            WhenEmpty x => form with { Text = x.Text },
            _ => form,
        };
    }

    /// <summary>Makes the step.</summary>
    /// <exception cref="RuleException">Something is missing or does not fit.</exception>
    /// <exception cref="NotFoundException">There is no such kind of step.</exception>
    public Step Read() => Kind switch
    {
        nameof(TidySpaces) => new TidySpaces(),
        nameof(RemoveText) => new RemoveText(Needed(Text, nameof(Text), "Rule.WhichCharacter")),
        nameof(CutOff) => new CutOff(Side, Whole(Count, nameof(Count), 1, MostCut)),
        nameof(DigitsOnly) => new DigitsOnly(),
        nameof(ReplaceText) => new ReplaceText(Needed(Text, nameof(Text), "Rule.WhatToReplace"), Typed.Exactly(With, nameof(With))),
        nameof(ChangeCase) => new ChangeCase(Case),
        nameof(PutInFront) => new PutInFront(Needed(Text, nameof(Text), "Rule.ValueMissing")),
        nameof(Translate) => new Translate(ReadPairs()),
        nameof(ReadNumber) => new ReadNumber(Numbers),
        nameof(FirstNumber) => new FirstNumber(),
        nameof(Calculate) => new Calculate(Calculation, ReadBy()),
        nameof(RoundTo) => new RoundTo(Whole(Places, nameof(Places), 0, MostPlaces)),
        nameof(KeepBetween) => ReadBetween(),
        nameof(ReadDate) => new ReadDate(Dates),
        nameof(ReadYesNo) => new ReadYesNo(),
        nameof(EmptyWhen) => new EmptyWhen(Needed(Text?.Trim(), nameof(Text), "Rule.ValueMissing")),
        nameof(EmptyWhenGtinWrong) => new EmptyWhenGtinWrong(),
        nameof(WhenEmpty) => new WhenEmpty(Needed(Text?.Trim(), nameof(Text), "Rule.ValueMissing")),
        _ => throw new NotFoundException(),
    };

    /// <summary>A blank is a text too: somebody may want to remove it.</summary>
    private static string Needed(string? typed, string field, string missing) => Typed.Exactly(typed, field) is { Length: > 0 } text ? text : throw new RuleException(missing, field);

    private static int Whole(string? typed, string field, int from, int to) =>
        Typed.Number(typed, field) is { } number && decimal.IsInteger(number) && number >= from && number <= to ? (int)number : throw new RuleException("Rule.Between", field, from, to);

    private decimal ReadBy()
    {
        var by = Typed.Number(By, nameof(By)) ?? throw new RuleException("Rule.ValueMissing", nameof(By));
        return by == 0 && Calculation == Calculation.DividedBy ? throw new RuleException("Rule.DivideByZero", nameof(By)) : by;
    }

    private KeepBetween ReadBetween()
    {
        var (minimum, maximum) = (Typed.Number(Minimum, nameof(Minimum)), Typed.Number(Maximum, nameof(Maximum)));
        return minimum is null && maximum is null ? throw new RuleException("Rule.LimitMissing", nameof(Minimum))
            : maximum < minimum ? throw new RuleException("Rule.BelowMinimum", nameof(Maximum))
            : new KeepBetween(minimum, maximum);
    }

    /// <summary>A line whose first field is empty is one that nobody has filled in.</summary>
    private IReadOnlyList<WordPair> ReadPairs()
    {
        var pairs = From.Select((from, place) => (From: Typed.Line(from, Limits.Text, nameof(From)), To: Typed.Line(To.ElementAtOrDefault(place), Limits.Text, nameof(From))))
            .Where(pair => pair.From is not null).Select(pair => new WordPair(pair.From!, pair.To ?? "")).ToList();
        return pairs.Count switch
        {
            0 => throw new RuleException("Rule.NoWords", nameof(From)),
            > Limits.WordPairs => throw new RuleException("Rule.TooManyWords", nameof(From), Limits.WordPairs),
            _ => pairs,
        };
    }
}
