using System.Globalization;
using System.Text;
using MatTransform.Core;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;

namespace MatTransform.Infrastructure.Log;

/// <summary>Writes lines of the log as a table that a spreadsheet opens.</summary>
/// <param name="zone">The clock of the pages.</param>
internal sealed class LogFile(TextWriter target, string language, TimeZoneInfo zone, CancellationToken cancel)
{
    private readonly char _separator = SpreadsheetCell.SeparatorOf(language);

    /// <summary>With a mark in front, by which the spreadsheet knows how the letters are written.</summary>
    public static StreamWriter Open(Stream target) => new(target, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true);

    public Task WriteHeadAsync() => WriteAsync([T("LogFile.Date"), T("LogFile.Level"), T("LogFile.What"), T("LogFile.Who"), T("LogFile.Email")]);

    public Task WriteAsync(LogLine line) => WriteAsync(
        [TimeZoneInfo.ConvertTimeFromUtc(line.At, zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), T("LogLevel." + line.Level), line.Text, line.Who ?? "MatTransform", line.Email ?? ""]);

    private Task WriteAsync(string[] cells) => target.WriteAsync((string.Join(_separator, cells.Select(cell => SpreadsheetCell.Write(cell, _separator))) + "\r\n").AsMemory(), cancel);

    private string T(string key) => TextCatalog.Get(language, key);
}
