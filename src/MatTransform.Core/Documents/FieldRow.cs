using MatTransform.Engine.Mapping;

namespace MatTransform.Core.Documents;

/// <summary>The headings under which the fields of a target stand. The numbers give their order.</summary>
public enum FieldGroup
{
    Article = 0,
    Prices = 1,
    Tiers = 2,
    Stock = 3,
}

/// <summary>A field of a target with what people read about it.</summary>
public sealed record FieldRow(TargetField Field, FieldGroup Group, string? Description = null);

public sealed record GoneField(string Id, string Name);

/// <summary>The fields of a target in their order.</summary>
public sealed record FieldList(IReadOnlyList<FieldRow> Rows)
{
    public static FieldList Empty { get; } = new([]);

    /// <summary>What deleted fields were called: a profile may still speak of them.</summary>
    public IReadOnlyList<GoneField> Gone { get; init; } = [];

    public FieldRow? Find(string? key) => Rows.FirstOrDefault(row => row.Field.Id == key);

    public IReadOnlyList<TargetField> ForEngine() => [.. Rows.Select(row => row.Field)];
}
