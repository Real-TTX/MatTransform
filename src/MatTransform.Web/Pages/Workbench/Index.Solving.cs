using MatTransform.Core.Bench;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Workbench;

/// <summary>A few words about what was just done. They go by themselves and nothing on the page moves for them.</summary>
/// <param name="CanUndo">It can be taken back with one click.</param>
public sealed record Said(string Text, bool CanUndo = false, bool IsWarning = false);

/// <summary>A button that could not do what it promised.</summary>
public sealed record Refusal(CountedFinding Finding, Advice Advice, SolutionResult Result);

/// <summary>The buttons that solve what was found, and taking a change back.</summary>
public sealed partial class IndexModel
{
    /// <summary>What was just done, where the page does not show it.</summary>
    public Said? Said { get; private set; }

    public Refusal? Refused { get; private set; }

    /// <summary>Does what was offered for an error. A step that still needs an answer is opened, filled in as far as possible.</summary>
    /// <param name="open">The person wants to set it themselves: the form of the step or of the rule is opened instead.</param>
    public async Task<IActionResult> OnPostAdviseAsync(string advice, bool open)
    {
        var page = await ShowFieldAsync();
        var found = View.Field?.Findings.FirstOrDefault(finding => finding.Advice.Any(one => one.Id == advice));
        var chosen = found?.Advice.First(one => one.Id == advice);
        if (chosen is { Solves: true } && !open)
        {
            return await SolveAsync(found!.Finding, chosen);
        }

        if (chosen is null && IsAgain)
        {
            WasLost = true; // it has been stored the first time
        }

        if (chosen is { Rule: { } rule })
        {
            (Station, Field, Row, Shape) = (chosen.Stage.ToString(), null, null, null);
            page = await ShowRulesAsync();
            await AskRuleAsync(Core.Rules.RowCatalog.Of(rule, RowStage), RowRuleInput.Fill(PageTexts.Language, rule, TypeOfRuled), null);
        }
        else if (chosen is { Step: { } step })
        {
            await AskAsync(StepCatalog.Of(step), FormOf(step), chosen.At);
        }

        return page; // without the error there is nothing to do any more
    }

    /// <summary>Takes the last change back, from wherever the person is by now.</summary>
    /// <param name="undo">The state of the draft that the change has made.</param>
    public async Task<IActionResult> OnPostUndoAsync(int undo)
    {
        var page = await DoAsync(() => bench.UndoAsync(Person, Draft, undo, Ct));
        if (!WasLost)
        {
            Said = Overtaken ? new Said(T("Bench.Undone.Not"), IsWarning: true) : new Said(T("Bench.Undone"));
            ModelState.Clear(); // the note says it all
        }

        return page;
    }

    private async Task<IActionResult> SolveAsync(CountedFinding finding, Advice advice)
    {
        var result = (SolutionResult?)null;
        var page = await DoAsync(async () => result = await bench.SolveAsync(Person, Draft, Revision, finding, advice, Ct));
        if (result is { Fault: not null })
        {
            Refused = new Refusal(finding, advice, result);
        }
        else if (result is not null)
        {
            Said = new Said(PageTexts.CountOf(result.Rows, advice.Rule is null ? "Bench.Solved" : "Bench.Solved.Rule"), CanUndo: true);
            Cursor = advice.Step is { } added && StepKeys.Of(Steps).ToList().IndexOf(StepKeys.Of([added])[0]) is var at and >= 0 ? $"step-{at}" : NewStep;
        }

        return page;
    }

    private async Task<IActionResult> RemoveAsync(string said, Func<ProfileContent, FieldList, ProfileContent> change)
    {
        var page = await ChangeAsync(change);
        Said = IsRefused ? null : new Said(T(said), CanUndo: true);
        return page;
    }
}
