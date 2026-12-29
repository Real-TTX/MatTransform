using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Core.Rules;

/// <summary>The headings under which steps are offered.</summary>
public enum StepGroup
{
    Text,
    Numbers,
    Date,
    Empty,
    More,
}

/// <summary>A step that can be added.</summary>
/// <param name="Key">The kind, and where one kind is offered twice also its setting.</param>
/// <param name="Step">How it begins.</param>
/// <param name="ForAll">It may run for all text fields at once.</param>
/// <param name="Ready">There is nothing to set, so it is added at once.</param>
/// <param name="InFile">It speaks of a file: another column, the same value in every row, a rule of the collection. A saved rule knows none, so it only exists in a profile.</param>
public sealed record StepOffer(string Key, StepGroup Group, Step Step, bool ForAll = false, bool Ready = false, bool InFile = false)
{
    public string Name(string language) => TextCatalog.Get(language, "Step." + Key);

    /// <summary>What it is good for.</summary>
    public string Text(string language) => TextCatalog.Get(language, $"Step.{Key}.Text");
}

/// <summary>The steps that can be added, and where a new one belongs.</summary>
public static class StepCatalog
{
    private static readonly StepOffer[] Offers =
    [
        new(nameof(TidySpaces), StepGroup.Text, new TidySpaces(), ForAll: true, Ready: true),
        new(nameof(RemoveText), StepGroup.Text, new RemoveText("€"), ForAll: true),
        new(nameof(CutOff), StepGroup.Text, new CutOff(Side.Start, 1), ForAll: true),
        new(nameof(DigitsOnly), StepGroup.Text, new DigitsOnly(), ForAll: true, Ready: true),
        new(nameof(ReplaceText), StepGroup.Text, new ReplaceText("-", " "), ForAll: true),
        new(nameof(ChangeCase), StepGroup.Text, new ChangeCase(LetterCase.Upper), ForAll: true),
        new(nameof(PutInFront), StepGroup.Text, new PutInFront("")),
        new(nameof(AppendColumn), StepGroup.Text, new AppendColumn("", ", "), InFile: true),
        new(nameof(Translate), StepGroup.Text, new Translate([]), ForAll: true),
        new("ReadNumber.German", StepGroup.Numbers, new ReadNumber(NumberStyle.German), Ready: true),
        new("ReadNumber.English", StepGroup.Numbers, new ReadNumber(NumberStyle.English), Ready: true),
        new(nameof(FirstNumber), StepGroup.Numbers, new FirstNumber(), Ready: true),
        new(nameof(Calculate), StepGroup.Numbers, new Calculate(Calculation.DividedBy, 1000)),
        new(nameof(RoundTo), StepGroup.Numbers, new RoundTo(2)),
        new(nameof(KeepBetween), StepGroup.Numbers, new KeepBetween(0, 255)),
        new(nameof(ReadDate), StepGroup.Date, new ReadDate(DateStyle.DayFirst)),
        new(nameof(EmptyWhen), StepGroup.Empty, new EmptyWhen(""), ForAll: true),
        new(nameof(WhenEmpty), StepGroup.Empty, new WhenEmpty("")),
        new(nameof(WhenEmptyColumn), StepGroup.Empty, new WhenEmptyColumn(""), InFile: true),
        new(nameof(FixedValue), StepGroup.Empty, new FixedValue(""), InFile: true),
        new(nameof(ReadYesNo), StepGroup.Empty, new ReadYesNo(), Ready: true),
        new(nameof(EmptyWhenGtinWrong), StepGroup.Empty, new EmptyWhenGtinWrong(), Ready: true),
        new(nameof(SavedSteps), StepGroup.More, new SavedSteps(""), ForAll: true, InFile: true),
    ];

    /// <param name="inFile">For a profile. A saved rule gets only the others.</param>
    public static IReadOnlyList<StepOffer> For(RuleStage stage, bool inFile = false) => [.. Offers.Where(offer => (stage == RuleStage.Field || offer.ForAll) && (inFile || !offer.InFile))];

    public static StepOffer? Find(string? key, bool inFile = false) => Array.Find(Offers, offer => offer.Key == key && (inFile || !offer.InFile));

    /// <summary>The offer that a step was made from.</summary>
    /// <exception cref="NotFoundException">Nobody offers it.</exception>
    public static StepOffer Of(Step step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var on = step with { Off = false };
        return Array.Find(Offers, offer => offer.Ready && offer.Step == on) ?? Array.Find(Offers, offer => offer.Step.GetType() == step.GetType()) ?? throw new NotFoundException();
    }

    public static bool Allows(RuleStage stage, Step step, bool inFile = false)
    {
        ArgumentNullException.ThrowIfNull(step);
        return For(stage, inFile).Any(offer => offer.Step.GetType() == step.GetType());
    }

    /// <summary>
    /// Adds a step where it does something. What works on text goes in front of the first step that makes a number or a date of it: behind that one there is no "€" left to remove. What reads a number goes in front
    /// of the first one that calculates with it.
    /// </summary>
    public static IReadOnlyList<Step> Add(IReadOnlyList<Step> steps, Step step)
    {
        ArgumentNullException.ThrowIfNull(steps);
        List<Step> after = [.. steps];
        var reads = step is TextStep or EmptyWhen or Translate ? after.FindIndex(Reads) : step is ReadNumber or FirstNumber ? after.FindIndex(other => other is NumberStep) : -1;
        after.Insert(reads < 0 ? after.Count : reads, step);
        return after;
    }

    private static bool Reads(Step step) => step is ReadNumber or FirstNumber or NumberStep or ReadDate or ReadYesNo or SavedSteps;
}
