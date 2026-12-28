using MatTransform.Infrastructure.Backup;

namespace MatTransform.Web.Infrastructure;

/// <summary>What the pages say about a <see cref="BackupWorry"/>.</summary>
public static class BackupWorryText
{
    /// <summary>One or two short sentences: what is wrong, and what to do when that is known.</summary>
    /// <param name="isLong">With when and why it failed.</param>
    public static string Of(BackupWorry worry, bool isLong)
    {
        ArgumentNullException.ThrowIfNull(worry);
        var texts = new PageTexts();
        return worry.Kind switch
        {
            BackupWorryKind.Folder => texts["BackupWorry.Folder"],
            BackupWorryKind.Failed when isLong => $"{texts["BackupWorry.Failed.At", texts.When(worry.At!.Value)]} {worry.Text}",
            BackupWorryKind.Failed => texts["BackupWorry.Failed"],
            BackupWorryKind.Old when worry.At is { } at => texts["BackupWorry.Old", texts.Date(at)],
            BackupWorryKind.Old => texts["BackupWorry.Never"],
            BackupWorryKind.Without => texts["BackupWorry.Without", worry.Text],
            _ => texts["BackupWorry.Short", worry.Text],
        };
    }
}
