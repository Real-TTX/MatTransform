namespace MatTransform.Engine.Mapping;

public enum FieldType
{
    Text,
    WholeNumber,
    Number,

    /// <summary>A number with exactly two places.</summary>
    Money,
    Date,
    DateTime,
    YesNo,

    /// <summary>EAN, UPC or GTIN with a check digit.</summary>
    Gtin,
}

/// <summary>One of the fields that the user wants to have in the end.</summary>
/// <param name="Id">Never changes, so that profiles still find the field after it was renamed.</param>
/// <param name="Name">What people read.</param>
/// <param name="TechnicalName">What stands in the output.</param>
public sealed record TargetField(string Id, string Name, string TechnicalName, FieldType Type)
{
    /// <summary>A row without this value is held back.</summary>
    public bool Required { get; init; }

    public decimal? Minimum { get; init; }

    public decimal? Maximum { get; init; }
}
