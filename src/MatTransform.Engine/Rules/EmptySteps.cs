using MatTransform.Engine.Values;

namespace MatTransform.Engine.Rules;

/// <summary>A word that means "no value", for example "auf Anfrage". A 0 also means 0,00.</summary>
public sealed record EmptyWhen(string Text) : Step
{
    private protected override Outcome Apply(Value value, StepContext context) =>
        !value.IsBlank && context.IsSame(value, Text) ? Value.Empty : value;
}

/// <summary>Rather no EAN than a wrong one.</summary>
public sealed record EmptyWhenGtinWrong : Step
{
    private protected override Outcome Apply(Value value, StepContext context) => Gtin.Read(value) is { Problem: null } right ? right : Value.Empty;
}

/// <summary>A value for the rows in which there is none.</summary>
public sealed record WhenEmpty(string Text) : Step
{
    private protected override Outcome Apply(Value value, StepContext context) => value.IsBlank ? context.TakeTyped(Text) : value;
}

/// <summary>Another column for the rows in which this one is empty.</summary>
public sealed record WhenEmptyColumn(string Column) : Step
{
    private protected override Outcome Apply(Value value, StepContext context) => value.IsBlank && context.Column(Column) is { } other ? context.TakeFrom(other) : value;
}

/// <summary>The same value in every row.</summary>
public sealed record FixedValue(string Text) : Step
{
    private protected override Outcome Apply(Value value, StepContext context) => context.TakeTyped(Text);
}

/// <summary>Steps from the library. The profile keeps the name, so a change there works everywhere.</summary>
public sealed record SavedSteps(string Name) : Step
{
    /// <summary>The runner puts the steps in the place of this one; when it still runs, there are none.</summary>
    private protected override Outcome Apply(Value value, StepContext context) => Outcome.Bad(ProblemCode.RuleMissing, Name);
}
