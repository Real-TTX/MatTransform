using MatTransform.Core.Documents;

namespace MatTransform.Core.Deliveries;

/// <summary>The name a browser gives for a file. It is only shown and handed out with a download, never used as a path.</summary>
public static class UploadName
{
    /// <summary>Without folders and control characters, and short enough, with its ending.</summary>
    public static string Of(string? sent)
    {
        var name = CleanText.Line(sent?[(sent.LastIndexOfAny(['/', '\\']) + 1)..]) ?? "?";
        if (name.Length <= Limits.FileName)
        {
            return name;
        }

        var ending = Path.GetExtension(name);
        ending = ending.Length <= 10 ? ending : "";
        return CleanText.Cut(name, Limits.FileName - ending.Length - 1) + ending;
    }
}
