using MatTransform.Core.Bench;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Files;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>Draws how the file is read.</summary>
internal static class ReadingViews
{
    private const int MostColumns = 100;

    /// <param name="file">The file as it is set.</param>
    /// <param name="automatic">The file as it is read without any setting, when that is known.</param>
    public static ReadingPart Draw(OpenFile file, OpenFile? automatic, Profile profile, Tally? tally)
    {
        var unsure = (tally?.Findings ?? []).Select(finding => finding.Code).Where(code => code is ProblemCode.NumberUnsure or ProblemCode.DateUnsure).Distinct();
        return file.Look(table => new ReadingPart(Used(table), automatic?.Look(Used), table.Lists, TableOf(table, profile), table.DamagedCharacters, [.. unsure]));
    }

    /// <summary>It cannot be read this way: the settings stay as they are, and below them the file stands as it is read without them.</summary>
    public static ReadingPart Draw(OpenFile? automatic, Profile profile, IReadOnlyList<SourceList>? lists)
    {
        var recognised = automatic?.Look(Used);
        var set = profile.Reading;
        var used = new ReadOptions { Kind = set.Kind ?? recognised?.Kind, List = set.List, HeaderRow = set.HeaderRow, Delimiter = set.Delimiter, Encoding = set.Encoding };
        return new ReadingPart(used, recognised, lists is { Count: > 0 } ? lists : automatic?.Look(table => table.Lists) ?? [], automatic?.Look(table => TableOf(table, profile)), 0, []);
    }

    private static ReadOptions Used(SourceTable table) => new() { Kind = table.Kind, List = table.List, HeaderRow = table.HeaderRow, Delimiter = table.Delimiter, Encoding = table.Encoding };

    private static RawTable TableOf(SourceTable table, Profile profile)
    {
        var used = profile.Fields.Select(field => field.Column).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var columns = table.Columns.Select(column => new RawColumn(column.Place, column.Name, used.Contains(column.Name))).ToList();
        var shown = columns.Count <= MostColumns ? columns : [.. columns.OrderByDescending(column => column.IsUsed).Take(MostColumns).OrderBy(column => column.Place)];
        return new RawTable(shown, table.Start, table.Kind is FileKind.Json or FileKind.Xml ? 0 : table.HeaderRow, columns.Count - shown.Count);
    }
}
