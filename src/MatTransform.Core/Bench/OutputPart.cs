using MatTransform.Core.Deliveries;
using MatTransform.Core.Targets;

namespace MatTransform.Core.Bench;

/// <summary>What goes out, and what speaks against it.</summary>
/// <param name="Findings">What was found in the rows, what holds them back first.</param>
/// <param name="Reasons">What concerns the whole list, the worst first.</param>
/// <param name="Outputs">All files that the target can make.</param>
/// <param name="First">The first articles, as they stand in the first file; nothing when there is none.</param>
/// <param name="Seen">What the numbers belong to, see <see cref="RunInput.Seen"/>.</param>
public sealed record OutputPart(IReadOnlyList<CountedFinding> Findings, IReadOnlyList<CheckReason> Reasons, IReadOnlyList<OutputChoice> Outputs, OutputPreview? First, string Seen)
{
    /// <summary>In the last list that went out nothing told the articles apart, so no list can be compared and none ever goes out by itself.</summary>
    public bool CannotCompare { get; init; }

    /// <summary>Why nothing can go out.</summary>
    public CheckReason? Block => Reasons.FirstOrDefault(reason => reason.Blocks);
}

/// <param name="Ending">The kind of file, for reading.</param>
public sealed record OutputChoice(string Key, string Name, string Ending, bool IsChosen);
