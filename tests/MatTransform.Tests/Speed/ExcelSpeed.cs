using System.Diagnostics;
using System.Globalization;
using MatTransform.Engine.Reading;
using MatTransform.Tests.Support;
using Xunit.Abstractions;

namespace MatTransform.Tests.Speed;

/// <summary>How long a workbook takes. The numbers stand in <c>docs/FILES.md</c>, and with them what follows from them.</summary>
public sealed class ExcelSpeed(ITestOutputHelper output)
{
    private const int Columns = 20;
    private static readonly string[] Names = ["Code", "Preis", "Farbe", "Bestand"];

    [SpeedTheory]
    [InlineData(50_000)]
    [InlineData(200_000)]
    public void Opening_and_one_pass(int rows)
    {
        var path = Path.Combine(Path.GetTempPath(), $"mattransform-{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var file = File.Create(path))
            {
                Lists.WriteXlsx(file, Table(rows));
            }

            using var stream = File.OpenRead(path);
            GC.Collect();
            var clock = Stopwatch.StartNew();
            using var table = SourceTable.Open(stream, "list.xlsx");
            var opened = clock.Elapsed;
            clock.Restart();
            var filled = table.Rows().Sum(row => row.Cells.Count(cell => !cell.IsBlank));
            var passed = clock.Elapsed;
            clock.Restart();
            _ = table.Rows().Take(10).Count();
            var first = clock.Elapsed;
            Assert.Equal((rows, Columns, rows * Columns), (table.RowCount, table.Columns.Count, filled));
            using var process = Process.GetCurrentProcess();
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{rows} x {Columns}, {stream.Length / 1024 / 1024} MB: open {opened.TotalSeconds:0.0} s, one pass {passed.TotalSeconds:0.0} s, the first ten rows {first.TotalSeconds:0.0} s, at most {process.PeakWorkingSet64 / 1024 / 1024} MB"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Half of the columns are texts, and half of those are different in every row, as in a real list.</summary>
    private static IEnumerable<object[]> Table(int rows)
    {
        yield return [.. Enumerable.Range(1, Columns).Select(i => (object)(i == 1 ? "Artikel-Nr." : $"{Names[(i - 1) % 4]} {i}"))];
        for (var row = 1; row <= rows; row++)
        {
            yield return [.. Enumerable.Range(0, Columns).Select(column => (column % 4) switch
            {
                0 => $"FK-{column}-{row}",
                1 => row * 0.25 + column,
                2 => $"Farbe {(row + column) % 50}",
                _ => (object)(row % 1000),
            })];
        }
    }
}
