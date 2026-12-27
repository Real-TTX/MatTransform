namespace MatTransform.Core.Documents;

/// <summary>A cell of a table that MatTransform writes for people, who open it in a spreadsheet.</summary>
public static class SpreadsheetCell
{
    /// <summary>What a spreadsheet expects between the cells in this language.</summary>
    public static char SeparatorOf(string language) => language == Languages.German ? ';' : ',';

    /// <summary>Puts a sign in front of what a spreadsheet would run as a formula: the text comes from other people. A number like -12,50 stays one.</summary>
    public static string Write(string text, char separator)
    {
        ArgumentNullException.ThrowIfNull(text);
        var guarded = IsFormula(text) ? "'" + text : text;
        return guarded.AsSpan().ContainsAny([separator, '"', '\r', '\n']) ? $"\"{guarded.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : guarded;
    }

    private static bool IsFormula(string text) => text.Length > 0 && (text[0] is '=' or '@' or '\t' or '\r' or '\n' || (text[0] is '+' or '-' && text.Any(char.IsLetter)));
}
