using System.Globalization;
using System.Text.RegularExpressions;

namespace MatTransform.Engine.Reading;

/// <summary>A name for a column that has none in the file. Every file without headings has the same ones, so they never say whose it is.</summary>
/// <param name="Number">Counted from 1.</param>
/// <param name="InHeadings">The file has headings, and only this one is empty.</param>
public sealed partial record MadeUpName(int Number, bool InHeadings)
{
    private const string Column = "Column ";
    private const string Empty = "Empty";

    /// <returns>Nothing for a name that stands in the file.</returns>
    public static MadeUpName? Of(string name) =>
        Pattern().Match(name) is { Success: true } made && int.TryParse(made.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? new(number, made.Groups[1].Value == Empty) : null;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{(InHeadings ? Empty : Column)}{Number}");

    [GeneratedRegex("^(Column |Empty)([0-9]+)$")]
    private static partial Regex Pattern();
}
