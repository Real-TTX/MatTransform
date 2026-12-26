using MatTransform.Core;
using MatTransform.Core.Log;

namespace MatTransform.Infrastructure.Log;

/// <summary>Makes the sentence of a line in the language of whoever reads it.</summary>
internal static class LogSentence
{
    public static string Of(LogAction action, IReadOnlyList<string> values, string language) =>
        TextCatalog.Get(language, "Log." + action, [.. values.Select((value, place) => Word(action, place, value, language))]);

    /// <summary>A role or a reason is stored by its name in the program.</summary>
    private static string Word(LogAction action, int place, string value, string language) => (action, place) switch
    {
        (LogAction.Invited or LogAction.RoleChanged, 1) => TextCatalog.Get(language, "Role." + value),
        (LogAction.MailFailed, 1) => TextCatalog.Get(language, "MailTrouble." + value),
        _ => value,
    };
}
