using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Bench;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;
using MatTransform.Web.Infrastructure;
using MatUi.Razor;

namespace MatTransform.Web.Pages.Workbench;

/// <summary>
/// How the file is read, as it was chosen. An empty value stands for what the file says about itself, so the next file may say something else. A list in JSON or XML is always named: in the
/// next file another one could look better.
/// </summary>
public sealed record ReadingInput
{
    private const string Tab = "tab";

    public FileKind? Kind { get; init; }

    public string? List { get; init; }

    public int? HeaderRow { get; init; }

    public string? Delimiter { get; init; }

    public TextEncoding? Encoding { get; init; }

    public NumberStyle? Numbers { get; init; }

    public DateStyle? Dates { get; init; }

    /// <summary>The key of the target.</summary>
    public string? Target { get; init; }

    /// <summary>What was set when the table was drawn in which somebody has clicked on a row.</summary>
    public string? Seen { get; init; }

    /// <summary>What becomes of the options that hold now. Those that only made sense for the old kind of file or the old sheet are dropped.</summary>
    public ReadOptions Over(ReadOptions now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (Kind != now.Kind)
        {
            return new ReadOptions { Kind = Kind };
        }

        return List == now.List
            ? now with { HeaderRow = HeaderRow, Delimiter = Delimiter is null ? null : Delimiter == Tab ? '\t' : Delimiter[0], Encoding = Encoding }
            : new ReadOptions { Kind = Kind, List = List, Delimiter = now.Delimiter, Encoding = now.Encoding };
    }

    public static string SeenOf(ReadOptions now)
    {
        ArgumentNullException.ThrowIfNull(now);
        return $"{now.Kind} {now.Delimiter} {now.List}".Trim();
    }

    public static string NameOf(char delimiter) => delimiter == '\t' ? Tab : delimiter.ToString();
}

/// <summary>The choices of one select, with the value that is chosen.</summary>
public sealed record Chosen(IReadOnlyList<Choice> Choices, string Value);

/// <summary>The selects that say how the file is read.</summary>
public static class ReadingChoices
{
    private const int MostHeaderRows = 20;

    /// <summary>Whether somebody has set something.</summary>
    public static bool IsChanged(Profile profile, ReadingPart reading)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(reading);
        var set = profile.Reading;
        return set.Kind is not null || set.HeaderRow is not null || set.Delimiter is not null || set.Encoding is not null || profile.Numbers is not null || profile.Dates is not null
            || (set.List is not null && reading.Recognised is { } found && set.List != found.List);
    }

    public static Chosen Kinds(ReadOptions set, ReadingPart reading) =>
        Of(Enum.GetValues<FileKind>(), kind => kind.ToString(), kind => EngineText.Of(PageTexts.Language, kind), set.Kind, reading.Used.Kind, reading.Recognised?.Kind);

    /// <summary>The sheets of a workbook, or the lists in JSON and XML with their number of articles. A sheet has more rows than articles, so it goes without.</summary>
    public static Chosen Lists(ReadOptions set, ReadingPart reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var names = reading.Lists.ToDictionary(list => list.Id);
        var used = reading.Used.List is { } one && names.ContainsKey(one) ? one : null;
        var isRecognised = reading.Used.Kind == FileKind.Excel && set?.List is null; // whoever has chosen a sheet keeps it, also when it is the one that would be recognised
        var chosen = isRecognised
            ? Of([.. names.Keys], id => id, id => names[id].Name, null, used, null)
            : new Chosen([.. names.Values.Select(list => new Choice(list.Id, list.Rows is { } rows && reading.Used.Kind != FileKind.Excel ? PageTexts.Get("Bench.List.Rows", list.Name, PageTexts.CountOf(rows, "Deliveries.Rows")) : list.Name))], used ?? "");
        var missing = set?.List ?? ""; // it stays set as long as nobody chooses another one
        return used is null ? new Chosen([new Choice(missing, PageTexts.Get("Bench.List.Choose")), .. chosen.Choices.Where(choice => choice.Value.Length > 0 && choice.Value != missing)], missing) : chosen;
    }

    public static Chosen HeaderRows(ReadOptions set, ReadingPart reading)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(reading);
        var rows = Enumerable.Range(1, MostHeaderRows).Append(0);
        rows = reading.Used.HeaderRow is > MostHeaderRows and { } far ? rows.Append(far) : rows;
        return Of([.. rows], row => row.ToString(CultureInfo.InvariantCulture), row => row == 0 ? PageTexts.Get("Bench.NoHeader") : UiHtml.Number(row), set.HeaderRow, reading.Used.HeaderRow, set is { Kind: null, List: null } ? reading.Recognised?.HeaderRow : null);
    }

    /// <summary>What a delimiter is called.</summary>
    public static string NameOf(char delimiter) => PageTexts.Get(delimiter switch { ';' => "Bench.Delimiter.Semicolon", ',' => "Bench.Delimiter.Comma", '\t' => "Bench.Delimiter.Tab", _ => "Bench.Delimiter.Bar" });

    public static Chosen Delimiters(ReadOptions set, ReadingPart reading) =>
        Of([';', ',', '\t', '|'], ReadingInput.NameOf, NameOf, set.Delimiter, reading.Used.Delimiter, set.Kind is null ? reading.Recognised?.Delimiter : null);

    public static Chosen Encodings(ReadOptions set, ReadingPart reading) =>
        Of(Enum.GetValues<TextEncoding>(), encoding => encoding.ToString(), encoding => EngineText.Of(PageTexts.Language, encoding), set.Encoding, reading.Used.Encoding, set.Kind is null ? reading.Recognised?.Encoding : null);

    /// <summary>Numbers and dates are recognised in every column on its own.</summary>
    public static Chosen Styles<T>(T? set)
        where T : struct, Enum => new([new Choice("", PageTexts.Get("Bench.PerColumn")), .. Web.Infrastructure.Choices.Of<T>()], set?.ToString() ?? "");

    /// <param name="set">What somebody has chosen.</param>
    /// <param name="used">What holds now.</param>
    /// <param name="recognised">What the file says; nothing when that is not known.</param>
    private static Chosen Of<T, TKept>(IReadOnlyList<T> all, Func<T, string> key, Func<T, string> label, TKept set, TKept used, TKept recognised)
        where T : notnull
    {
        var found = set is null ? used : recognised;
        var choices = all.Select(value => new Choice(Equals(value, found) ? "" : key(value), label(value))).ToList();
        if (found is null)
        {
            choices.Insert(0, new Choice("", PageTexts.Get("Bench.Recognised")));
        }

        return new Chosen(choices, set is T chosen && !Equals(chosen, found) ? key(chosen) : "");
    }
}
