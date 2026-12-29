using System.Text;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

/// <summary>Files that would take too long: they are read without detours, or whoever waits can break them off.</summary>
public sealed class LargeFileTests
{
    /// <summary>A price, and behind it one more cell in another place.</summary>
    private static Make.Raw With(string more) => new("", $"<v>1.5</v></c>{more}<v>7</v>");

    [Fact]
    public void A_cell_at_the_far_right_makes_no_other_row_wide()
    {
        using var table = Make.Sheet([["Nr", "Preis"], ["A1", 2.5], ["A2", With("<c r=\"XFD3\">")], [], ["A3", 3.5]]);
        Assert.Equal(["Nr", "Preis", "Empty16382"], table.Names());
        Assert.Equal(["A1|2.5|", "A2|1.5|7", "A3|3.5|"], table.Lines());
        Assert.Equal([2, 2, 16_384, 0, 2], table.Start.Select(row => row.Cells.Count));
    }

    /// <summary>Such a sheet does not say clearly how far its rows reach, and then all cells are looked at.</summary>
    [Theory]
    [InlineData("</row><row r=\"9\"><c r=\"XFD9\"><v>1</v></c></row><row r=\"4\"><c r=\"B4\">")]
    [InlineData("</row><row><c><v>A4</v></c><c r=\"XFD4\">")]
    public void No_cell_is_lost_when_the_rows_are_in_disorder(string more)
    {
        using var table = Make.Sheet([["Nr", "Preis"], ["A1", 2.5], ["A2", With(more)]]);
        Assert.Contains("7", string.Join('|', table.Lines()).Split('|'));
        Assert.Contains("A2|1.5|", table.Lines());
    }

    [Theory]
    [InlineData("Nr;Preis\nA1;1,50\nA2;2,50\n;\nA3;3,50", "list.csv")]
    [InlineData("""[{ "nr": 1, "price": 1.5 }, { "nr": 2 }, { "price": 3.5 }]""", "list.json")]
    public void A_list_with_more_cells_than_wanted_is_refused(string text, string name)
    {
        using var enough = SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes(text)), name, mostCells: 6);
        Assert.Equal((3, 2), (enough.RowCount, enough.Columns.Count));
        Assert.Equal(ReadProblem.TooManyCells, Assert.Throws<ReadException>(() => SourceTable.Open(new MemoryStream(Encoding.UTF8.GetBytes(text)), name, mostCells: 5)).Problem);
    }

    [Fact]
    public void Whoever_does_not_wait_any_longer_stops_the_reading()
    {
        var workbook = Make.Excel(("a", false, [["Nr", "Preis"], ["A1", 1.5], ["A2", 2.5]]));
        using var stop = new CancellationTokenSource();
        using var table = SourceTable.Open(new MemoryStream(workbook), "list.xlsx", stop: stop.Token);
        Assert.Equal(2, table.Rows().Count());
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => table.Rows().Count());
        Assert.Throws<OperationCanceledException>(() => SourceTable.Open(new MemoryStream(workbook), "list.xlsx", stop: stop.Token));
        Assert.Throws<OperationCanceledException>(() => SourceTable.Open(new MemoryStream("[{ \"nr\": 1 }]"u8.ToArray()), "list.json", stop: stop.Token));

        table.Stop = CancellationToken.None;
        Assert.Equal(2, table.Rows().Count());
    }

    [Fact]
    public void The_samples_of_a_column_keep_their_kind()
    {
        using var table = Make.Sheet([["Nr", "Preis", "Ab", "Aktiv"], ["A1", 1.5, new DateTime(2027, 2, 1), true], ["A2", "auf Anfrage", null, true]]);
        Assert.Equal([ValueKind.Number, ValueKind.Text], table.Columns[1].SampleValues.Select(value => value.Kind));
        Assert.Equal((ValueKind.Date, ValueKind.YesNo), (table.Columns[2].SampleValues[0].Kind, table.Columns[3].SampleValues[0].Kind));
        Assert.Equal(["1.5", "auf Anfrage"], table.Columns[1].Samples);
    }
}
