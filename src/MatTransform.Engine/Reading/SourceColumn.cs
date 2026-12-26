using MatTransform.Engine.Mapping;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Reading;

public sealed class SourceColumn
{
    private readonly ColumnScout _scout;
    private readonly FileStyle _file;

    internal SourceColumn(string name, ColumnScout scout, FileStyle file)
    {
        Name = name;
        _scout = scout;
        _file = file;
    }

    /// <summary>The name from the header. Without a header it is <c>Column 1</c>, without a name <c>Empty1</c>, and the second column of the same name is <c>Preis_2</c>.</summary>
    public string Name { get; }

    /// <summary>In how many rows something stands in this column.</summary>
    public int Filled => _scout.Filled;

    /// <summary>The first few different values.</summary>
    public IReadOnlyList<string> Samples => _scout.Samples;

    /// <summary>How numbers and dates are written in this column, as far as the file alone says it. A transformation knows more: which columns hold prices and which article numbers.</summary>
    public ColumnStyle Style => _scout.Style.Decide(null, null, _file);

    internal StyleScout Scout => _scout.Style;

    internal bool HoldsCodes => _scout.HoldsCodes;
}

/// <summary>Collects what the rows say about a column.</summary>
internal sealed class ColumnScout
{
    private const int SamplesToKeep = 3;
    private const int LongestSample = 200;

    private readonly List<string> _samples = [];

    public string Header { get; set; } = string.Empty;

    public int Filled { get; private set; }

    public StyleScout Style { get; } = new();

    public IReadOnlyList<string> Samples => _samples;

    /// <summary>Article numbers like 4711.01 say nothing about prices, so a column with the name of a number is not asked how the file writes numbers.</summary>
    public bool HoldsCodes => ColumnName.Of(Header).IsCode;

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
            text = text.Length > LongestSample ? text[..LongestSample] : text;
            if (!_samples.Contains(text))
            {
                _samples.Add(text);
            }
        }
    }
}
