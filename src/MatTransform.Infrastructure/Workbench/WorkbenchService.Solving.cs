using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Engine.Reading;

namespace MatTransform.Infrastructure.Workbench;

/// <summary>The part for the buttons that solve a finding with one click.</summary>
public sealed partial class WorkbenchService
{
    /// <summary>
    /// Does what a button promises, or nothing at all. The button was offered after a look at some rows, so before anything is stored all rows of the file are compared with what would become
    /// of them.
    /// </summary>
    /// <param name="finding">What the button stands at. It belongs to a field.</param>
    /// <returns>How many rows it has solved. With a fault nothing was stored.</returns>
    /// <exception cref="ConflictException">Somebody else has changed something in the meantime.</exception>
    public async Task<SolutionResult> SolveAsync(Person actor, long id, int revision, CountedFinding finding, Advice advice, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentNullException.ThrowIfNull(advice);
        var field = finding.Field ?? throw new NotFoundException();
        var loaded = await drafts.LoadAsync(actor, id, cancel);
        if (loaded.Draft.Revision != revision)
        {
            throw new ConflictException();
        }

        if (await TryAllAsync(loaded, SolutionTrial.With(loaded.Run.Input, loaded.Draft.Content, advice, field), finding, advice, cancel) is var result && result.Fault is not null)
        {
            return result;
        }

        await drafts.ChangeAsync(actor, id, revision, async draft =>
        {
            var now = await drafts.LoadAsync(draft, cancel);
            draft.Content = now.Run.Input.InputHash() == loaded.Run.Input.InputHash() ? advice.Apply(draft.Content, field, now.Run.Input.Meant) : throw new ConflictException(); // the target or a saved rule
        }, cancel);
        return result;
    }

    /// <summary>Takes back the last change, wherever it was made.</summary>
    /// <param name="revision">The state that the change has made.</param>
    /// <exception cref="ConflictException">Something else was changed since then.</exception>
    /// <exception cref="RuleException">MatTransform was started anew and does not know any more how it was before.</exception>
    public Task UndoAsync(Person actor, long id, int revision, CancellationToken cancel = default)
    {
        Check(actor);
        return drafts.UndoAsync(actor, id, revision, cancel);
    }

    private async Task<SolutionResult> TryAllAsync(LoadedDraft loaded, RunInput after, CountedFinding finding, Advice advice, CancellationToken cancel)
    {
        var before = loaded.Run.Input;
        try
        {
            return loaded.File is null ? new SolutionResult(0, SolutionFault.NotCounted) : await counter.ReadAsync(loaded.File, before.Profile.Reading, (_, table) => Compare(table), cancel);
        }
        catch (Exception ex) when (CountFailure.Of(ex) is not null && !cancel.IsCancellationRequested)
        {
            return new SolutionResult(0, SolutionFault.NotCounted);
        }

        // the file goes by once for both, and once more for every rule that has to know the last one of several rows
        SolutionResult Compare(SourceTable table)
        {
            var check = new SolutionCheck(before.Fields, finding, advice.Rule is not null);
            var (was, now) = (before.On(table).Start(table.Rows()), after.On(table).Start(table.Rows()));
            foreach (var row in table.Rows())
            {
                check.Add(was(row), now(row));
            }

            return check.Result;
        }
    }
}
