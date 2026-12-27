using System.Text.RegularExpressions;
using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>Takes a whole list through its profile: once to see what comes of it, or once for every file that is wanted. It changes nothing.</summary>
internal sealed class Calculation(AppDbContext db, OpenFiles open, RunGate gate, RunInputs inputs, RunProgress progress, FixedSettings settings, TimeProvider clock)
{
    /// <param name="files">Gets the files. It stays empty when they were not wanted, or when something speaks against them.</param>
    /// <returns>The result, and the columns of the file.</returns>
    public async Task<(DeliveryRun Run, IReadOnlyList<string> Columns)> RunAsync(Delivery delivery, SupplierProfile profile, ProfileVersion version, RunOrder order, MadeFiles files, CancellationToken cancel)
    {
        var prepared = await inputs.BuildAsync(version.Content, cancel);
        var input = prepared.Input;
        var run = new DeliveryRun { DeliveryId = delivery.Id, VersionId = version.Id, VersionNumber = version.Number, Input = input, Seen = input.Seen() };
        var isFirst = !await db.Log.AnyAsync(x => x.ProfileId == profile.Id && x.Action == LogAction.FilesWritten, cancel);
        var changed = order.Mode == RunMode.Write && order.Seen != run.Seen;
        var chosen = order.Mode == RunMode.Write && !changed ? input.Outputs.Where(output => order.Outputs.Contains(output.Key)).ToList() : [];
        progress.Set(delivery.Id, new RunState(chosen.Count > 0 ? RunMode.Write : RunMode.Judge, 1, Math.Max(1, chosen.Count), 0, delivery.Rows ?? 0));
        try
        {
            using var rented = await open.RentAsync(new KnownFile(delivery.Id, delivery.FileName, input.Profile.Reading.Kind ?? delivery.Kind ?? FileKind.Delimited, delivery.Size), input.Profile.Reading, cancel);
            using var place = await gate.EnterAsync(GatePlace.Jobs, rented.File.IsHeavy, cancel);
            var (file, passes) = (1, Math.Max(1, chosen.Count));
            var pass = await rented.File.ReadAsync(table => new RunPass(table, input, done => progress.Set(delivery.Id, new RunState(chosen.Count > 0 ? RunMode.Write : RunMode.Judge, file, passes, done, rented.File.RowCount))), cancel);
            var examined = new Examined(0, pass.MissingColumns, pass.MissingRules, prepared.GoneNames(version.Content), pass.DamagedCharacters, input.Outputs.Count, input.Broken(), version.Content.AlwaysAsk, isFirst);
            if (chosen.Count == 0 || RunJudge.Blocking(examined).Any())
            {
                chosen.Clear();
                await InTimeAsync(rented.File, _ => pass.Count(), cancel);
            }

            foreach (var (at, output) in chosen.Index())
            {
                file = at + 1;
                await WriteAsync(rented.File, pass, output, at == 0, delivery, profile, order, files, cancel);
                if (pass.Report.Good == 0)
                {
                    files.Drop();
                    break;
                }
            }

            pass.Fill(run);
            var reasons = RunJudge.Of(examined with { Good = run.Good });
            run.Reasons = changed ? [new CheckReason(CheckCode.Changed), .. reasons] : reasons;
            return (run, pass.Columns);
        }
        catch (ReadException ex)
        {
            run.Reasons = [CheckReason.Of(ex)];
        }
        catch (UnreadableException ex)
        {
            run.Reasons = [CheckReason.Of(new DeliveryReason(ex.Trouble))];
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            run.Reasons = [CheckReason.Of(new DeliveryReason(FileTrouble.TooSlow))];
        }

        files.Drop();
        return (run, []);
    }

    private async Task WriteAsync(OpenFile list, RunPass pass, RunOutput output, bool isFirst, Delivery delivery, SupplierProfile profile, RunOrder order, MadeFiles files, CancellationToken cancel)
    {
        var now = settings.Now(clock);
        var name = FileNames.Build(output.Output.FileName, delivery.FileName, profile.Name, now, output.Output.Format.FileEnding);
        var target = files.Add(new OutputFile { Kind = OutputFileKind.Output, OutputKey = output.Key, Name = output.Name, FileName = files.Unique(name) });
        if (!isFirst)
        {
            await InTimeAsync(list, _ => files.Note(target, pass.Write(output, target)), cancel);
            return;
        }

        await InTimeAsync(list, table =>
        {
            var stayOut = (HeldBackCsv?)null;
            var file = new OutputFile { Kind = OutputFileKind.HeldBack, FileName = HeldBackCsv.FileName };
            try
            {
                files.Note(target, pass.CountAndWrite(output, target, () => stayOut = new HeldBackCsv(files.Add(file), order.Language, table.Columns, pass.Fields)));
                file.Rows = stayOut?.Rows ?? 0;
            }
            finally
            {
                stayOut?.Dispose();
            }
        }, cancel);
    }

    /// <summary>One pass over all rows. Waiting for the file does not count.</summary>
    private static async Task InTimeAsync(OpenFile file, Action<SourceTable> work, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(Limits.RunSeconds));
        await file.ReadAsync(table =>
        {
            work(table);
            return true;
        }, limit.Token);
    }
}
