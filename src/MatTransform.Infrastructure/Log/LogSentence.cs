using System.Globalization;
using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;

namespace MatTransform.Infrastructure.Log;

/// <summary>Makes the sentence of a line in the language of whoever reads it.</summary>
internal static class LogSentence
{
    public static string Of(LogAction action, IReadOnlyList<string> values, string language) => action == LogAction.FileUnreadable
        ? TextCatalog.Get(language, "Log.FileUnreadable", values[0], new DeliveryReason(Enum.Parse<FileTrouble>(values[1]), [.. values.Skip(2)]).Heading(language))
        : TextCatalog.Get(language, "Log." + action, [.. values.Select((value, place) => Word(action, place, value, language))]) + LeftOut("Log.LeftOut", action, values, language);

    /// <summary>The same on the page of the delivery it is about, where nobody needs the name of the file.</summary>
    /// <param name="isAlone">No person has done it.</param>
    public static string InHistory(LogAction action, IReadOnlyList<string> values, string language, bool isAlone = false)
    {
        var name = action == LogAction.FilesWritten && isAlone ? "WrittenAlone" : action.ToString();
        var single = action is LogAction.FileRead or LogAction.Calculated or LogAction.FilesWritten && values[1] == "1" ? ".One" : "";
        return TextCatalog.Get(language, $"History.{name}{single}", [.. values.Select((value, place) => Word(action, place, value, language))]) + LeftOut("History.LeftOut", action, values, language);
    }

    /// <summary>The rows that a rule has left out. Lines from before there were rules say nothing about them.</summary>
    private static string LeftOut(string key, LogAction action, IReadOnlyList<string> values, string language)
    {
        var place = action switch { LogAction.Calculated => 3, LogAction.FilesWritten => 4, _ => values.Count };
        return values.Count > place && values[place] != "0" ? TextCatalog.Get(language, key, Word(action, place, values[place], language)) : "";
    }

    /// <summary>"“Net” instead of “EK”, from now on".</summary>
    private static string Answered(ColumnAnswer answer, string language) => TextCatalog.Get(language, "AnswerKind." + answer.Kind, answer.Column, answer.NewColumn);

    /// <summary>A role or a reason is stored by its name in the program.</summary>
    private static string Word(LogAction action, int place, string value, string language) => (action, place) switch
    {
        (LogAction.Invited or LogAction.RoleChanged, 1) => TextCatalog.Get(language, "Role." + value),
        (LogAction.MailFailed, 1) => TextCatalog.Get(language, "MailTrouble." + value),
        (LogAction.BackupFailed, 0) => TextCatalog.Get(language, "BackupTrouble." + value),
        (LogAction.BackupRestored, 0) => DateOnly.ParseExact(value, "O", CultureInfo.InvariantCulture).ToString(TextCatalog.Get(language, "Check.Day") + " yyyy", CultureInfo.GetCultureInfo(language)),
        (LogAction.KeepChanged, 0) when value == "0" => TextCatalog.Get(language, "Log.KeepChanged.All"),
        (LogAction.ProfileSaved, 2) => EngineJson.Read<VersionTitle>(value).Text(language),
        (LogAction.FileRead, 1 or 2) or (LogAction.Calculated or LogAction.FilesWritten, 1 or 2 or 3 or 4) => int.Parse(value, CultureInfo.InvariantCulture).ToString("N0", CultureInfo.GetCultureInfo(language)),
        (LogAction.QuestionAnswered, 0) => string.Join(", ", EngineJson.Read<IReadOnlyList<ColumnAnswer>>(value).Select(answer => Answered(answer, language))),
        _ => value,
    };
}
