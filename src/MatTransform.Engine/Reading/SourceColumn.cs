using System.Text.RegularExpressions;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

public sealed class SourceColumn
{
    private readonly ColumnScout _scout;
    private readonly FileStyle _file;

    internal SourceColumn(string name, int place, ColumnScout scout, FileStyle file)
    {
        Name = name;
        Place = place;
        _scout = scout;
        _file = file;
    }

    /// <summary>The name from the header. Without a header it is <c>Column 1</c>, without a name <c>Empty1</c>, and the second column of the same name is <c>Preis_2</c>.</summary>
    public string Name { get; }

    /// <summary>Where its values stand in the rows of <see cref="SourceTable.Start"/>, which hold the empty columns too.</summary>
    public int Place { get; }

    /// <summary>In how many rows something stands in this column.</summary>
    public int Filled => _scout.Filled;

    /// <summary>The first few different values as text. A long one is cut.</summary>
    public IReadOnlyList<string> Samples => [.. _scout.Samples.Select(sample => sample.AsText())];

    /// <summary>The same with their kind.</summary>
    public IReadOnlyList<Value> SampleValues => _scout.Samples;

    /// <summary>How numbers and dates are written in this column, as far as the file alone says it. A transformation knows more: which columns hold prices and which article numbers.</summary>
    public ColumnStyle Style => _scout.Style.Decide(null, null, _file);

    internal ColumnScout Scout => _scout;
}

/// <summary>Collects what the rows say about a column.</summary>
internal sealed partial class ColumnScout
{
    private const int SamplesToKeep = 3;
    private const int LongestSample = 200;

    private readonly List<Value> _samples = [];

    public string Header { get; set; } = string.Empty;

    public int Filled { get; private set; }

    /// <summary>It has a name or a value. The others are only passed over.</summary>
    public bool IsColumn => Filled > 0 || Header.Length > 0;

    public StyleScout Style { get; } = new();

    public IReadOnlyList<Value> Samples => _samples;

    /// <summary>The column has the name of a number: Nr., Code, EAN, SKU.</summary>
    public bool HoldsCodes => ColumnName.Of(Header).IsCode;

    /// <summary>What the column has to say about the numbers of the whole file.</summary>
    /// <param name="use">What the profile makes of the column. That it holds prices counts all the same.</param>
    public Voice VoiceFor(Voice use)
    {
        var words = ColumnName.Of(Header).Words;
        return use == Voice.Field ? use
            : HoldsCodes || (words.Count > 0 && NoAmounts().IsMatch(words[^1])) ? Voice.None
            : Style.HasAmounts || words.Any(ValueName.IsPriceWord) || ValueName.Of(Header).IsPrice ? Voice.Price
            : use;
    }

    public void Look(Value value)
    {
        if (value.IsBlank)
        {
            return;
        }

        Filled++;
        Style.Look(value);
        if (_samples.Count < SamplesToKeep)
        {
            var text = value.AsText();
            var sample = text.Length > LongestSample ? Value.Of(text[..LongestSample]) : value;
            if (!_samples.Exists(known => known.AsText() == sample.AsText()))
            {
                _samples.Add(sample);
            }
        }
    }

    /// <summary>Ids, groups and sizes: 12,45 are two categories, 1.10 is a group and 36,5 a shoe. None of them says how prices are written. In German they end a longer word: Warengruppe.</summary>
    [GeneratedRegex("(?:gruppe|kategorie|groesse)n?$|^(?:ids?|category|categories|groups?|tags?|sizes?)$", RegexOptions.CultureInvariant)]
    private static partial Regex NoAmounts();
}
