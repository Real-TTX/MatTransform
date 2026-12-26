using System.Globalization;
using System.Text;
using MatTransform.Core;
using MatTransform.Core.Log;

namespace MatTransform.Infrastructure.Log;

/// <summary>Writes lines of the log as a table that a spreadsheet opens.</summary>
/// <param name="zone">The clock of the pages.</param>
internal sealed class LogFile(TextWriter target, string language, TimeZoneInfo zone, CancellationToken cancel)
{
    /// <summary>What a spreadsheet expects in this language.</summary>
    private readonly char _separator = language == Languages.German ? ';' : ',';

    /// <summary>With a mark in front, by which the spreadsheet knows how the letters are written.</summary>
    public static StreamWriter Open(Stream target) => new(target, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true);

    public Task WriteHeadAsync() => WriteAsync([T("LogFile.Date"), T("LogFile.Level"), T("LogFile.What"), T("LogFile.Who"), T("LogFile.Email")]);

    public Task WriteAsync(LogLine line) => WriteAsync(
        [TimeZoneInfo.ConvertTimeFromUtc(line.At, zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), T("LogLevel." + line.Level), line.Text, line.Who ?? "MatTransform", line.Email ?? ""]);

    /// <summary>Puts a sign in front of what a spreadsheet would run as a formula: names come from people. A number like -12,50 stays one.</summary>
    internal static string Cell(string text, char separator)
    {
        var guarded = text.Length > 0 && (text[0] is '=' or '@' or '\t' or '\r' or '\n' || (text[0] is '+' or '-' && text.Any(char.IsLetter))) ? "'" + text : text;
        return guarded.AsSpan().ContainsAny([separator, '"', '\r', '\n']) ? $"\"{guarded.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : guarded;
    }

    private Task WriteAsync(string[] cells) => target.WriteAsync((string.Join(_separator, cells.Select(cell => Cell(cell, _separator))) + "\r\n").AsMemory(), cancel);

    private string T(string key) => TextCatalog.Get(language, key);
}
