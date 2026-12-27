using MatTransform.Core;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Deliveries;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>Draws what goes out. What would block the job blocks the button, so nobody saves something that then stops.</summary>
internal static class OutputViews
{
    public static OutputPart Draw(BenchSource source, PreparedRun prepared, DateTime now)
    {
        var (input, content) = (prepared.Input, source.Draft.Content);
        var (columns, rules, damaged) = source.Look(table =>
        {
            var run = input.On(table);
            return ((IReadOnlyList<string>)[.. run.MissingColumns], (IReadOnlyList<string>)[.. run.MissingRules], table.DamagedCharacters);
        });
        var reasons = RunJudge.Of(new Examined(source.Known.Good, columns, rules, prepared.GoneNames(content), damaged, input.Outputs.Count, input.Broken(), AlwaysAsk: false, IsFirst: false));
        return new OutputPart([.. source.Known.Findings.OrderByDescending(finding => finding.Blocks).ThenByDescending(finding => finding.Rows)], reasons, Choices(prepared, content.Outputs), First(source, input, now), input.Seen());
    }

    /// <summary>The file cannot be read, so there is nothing to say but which files there are.</summary>
    public static OutputPart Closed(PreparedRun prepared, IReadOnlyList<string> chosen) => new([], [], Choices(prepared, chosen), null, prepared.Input.Seen());

    private static IReadOnlyList<OutputChoice> Choices(PreparedRun prepared, IReadOnlyList<string> chosen) =>
        [.. prepared.Outputs.Select(output => new OutputChoice(output.Key, output.Name, output.Content.Format.FileEnding[1..].ToUpperInvariant(), chosen.Contains(output.Key)))];

    private static OutputPreview? First(BenchSource source, RunInput input, DateTime now)
    {
        if (input.Outputs is not [var first, ..] || source.Known.First.Count == 0)
        {
            return null;
        }

        try
        {
            return OutputTrial.Run(first.Output, input.Fields, source.Known.First, source.Draft.FileName ?? "", source.Draft.Name, now);
        }
        catch (RuleException)
        {
            return null; // stands among the reasons
        }
    }
}
