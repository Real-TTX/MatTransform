namespace MatTransform.Engine.Values;

/// <summary>What can be wrong with a value. The words for it belong to the interface, not to the engine.</summary>
public enum ProblemCode
{
    /// <summary>A field that must be filled is empty.</summary>
    Missing,
    NotANumber,

    /// <summary>12.50 in a column that is written the German way.</summary>
    EnglishNumber,

    /// <summary>12,50 in a column that is written the English way.</summary>
    GermanNumber,
    NotWhole,

    /// <summary>More digits than the engine can calculate with.</summary>
    NumberTooBig,

    /// <summary>One number or two: "10 500 ml".</summary>
    NumberUnclear,

    /// <summary>Most prices of the column are in euro, and this one is in francs or for a hundred pieces. The number was taken without it. Only a hint.</summary>
    OtherUnit,

    /// <summary>1.234 was read, and nothing proves that it is not the other number. Only a hint.</summary>
    NumberUnsure,

    /// <summary>A price had more than two places. Only a hint.</summary>
    Rounded,

    /// <summary>A price below half a cent would go out as nothing.</summary>
    RoundsToZero,
    BelowMinimum,
    AboveMaximum,
    NotADate,

    /// <summary>05/04/2026 was read, and nothing proves that it is not the other day. Only a hint.</summary>
    DateUnsure,

    /// <summary>The time names a zone of its own and was taken as it stands. Only a hint; <see cref="Mapping.Profile.TimeZone"/> settles it.</summary>
    TimeZoneIgnored,
    NotYesNo,

    /// <summary>An EAN has 8, 12, 13 or 14 digits.</summary>
    NotAGtin,

    /// <summary>The last digit of the EAN does not fit the others. Only a hint, the value goes out as it is.</summary>
    GtinCheckDigit,
    DivideByZero,

    /// <summary>A profile names a saved rule that does not exist any more.</summary>
    RuleMissing,

    /// <summary>A rule of the profile asked to be told.</summary>
    Reported,

    /// <summary>
    /// A rule could not compare the value, so it left the row alone: "auf Anfrage" with 100, 500 g with 1 kg, 10 m with 10, #N/A, or a 1.450 that is less than 5 when it is read the
    /// other way.
    /// Only a hint.
    /// </summary>
    NotComparable,

    /// <summary>The cell of the sheet holds an error such as #N/A.</summary>
    CellError,

    /// <summary>The cell of the sheet holds a formula that was never calculated.</summary>
    NotCalculated,

    /// <summary>The line has more cells than the list has columns, so everything behind the surplus one stands in the wrong place.</summary>
    TooManyCells,

    /// <summary>The line ends too early, so a price may be missing or stand in the wrong place. Only a hint.</summary>
    TooFewCells,

    /// <summary>A merged cell of Excel gives several rows the same article number. They may be variants, or one article in two lines. Only a hint.</summary>
    RepeatedNumber,

    /// <summary>A price of the row is merged across several columns with a name, and only the first of them has it. Only a hint.</summary>
    MergedAcross,

    /// <summary>The empty cell takes the value above it, and the line there has too many cells, so nobody knows the value.</summary>
    UnknownAbove,

    /// <summary>A step has put so much into the text that no field can want it.</summary>
    TooLong,

    /// <summary>An object, a list or an element with elements inside, and a field takes one value.</summary>
    ValuesInside,

    /// <summary>A text goes out with blanks at its start or its end. Only a hint.</summary>
    SpacesAround,
}

/// <param name="Code">What is wrong.</param>
/// <param name="Found">The value as it stood there.</param>
/// <param name="Limit">The limit it broke, for <see cref="ProblemCode.BelowMinimum"/> and <see cref="ProblemCode.AboveMaximum"/>.</param>
public sealed record Problem(ProblemCode Code, string? Found = null, decimal? Limit = null)
{
    /// <summary>The row is held back. A hint lets it go out.</summary>
    public bool Blocks => Code is not (ProblemCode.GtinCheckDigit or ProblemCode.Reported or ProblemCode.NotComparable
        or ProblemCode.TooFewCells or ProblemCode.RepeatedNumber or ProblemCode.MergedAcross or ProblemCode.NumberUnsure or ProblemCode.DateUnsure
        or ProblemCode.Rounded or ProblemCode.TimeZoneIgnored or ProblemCode.OtherUnit or ProblemCode.SpacesAround);
}

/// <summary>A value, and what is wrong with it. A value with a blocking problem is empty.</summary>
public readonly record struct Outcome(Value Value, Problem? Problem = null)
{
    public static implicit operator Outcome(Value value) => new(value);

    public static implicit operator Outcome(Problem problem) => new(Value.Empty, problem);

    public static Outcome Bad(ProblemCode code, string? found = null) => new Problem(code, found);
}
