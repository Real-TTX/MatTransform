using System.Globalization;
using System.Text.RegularExpressions;
using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Log;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;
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
        var run = new DeliveryRun { DeliveryId = delivery.Id, VersionId = version.Id, VersionNumber = version.Number, Input = input, Seen = input.Seen(), Order = order };
        var isFirst = !await db.Log.AnyAsync(x => x.ProfileId == profile.Id && x.Action == LogAction.FilesWritten, cancel);
        var changed = order.Mode == RunMode.Write && order.Seen != run.Seen;
        CheckReason? news = order.Version is { } known && known != version.Number ? new(CheckCode.NewVersion, version.Number.ToString(CultureInfo.InvariantCulture)) : changed ? new(CheckCode.Changed) : null;
        var chosen = order.Mode == RunMode.Write && !changed ? input.Outputs.Where(output => order.Outputs.Contains(output.Key)).ToList() : [];
        var there = await db.Files.Where(x => x.RunId == delivery.WrittenRunId).Select(x => new { x.OutputKey, x.FileName }).ToListAsync(cancel);
        progress.Set(delivery.Id, new RunState(chosen.Count > 0 ? RunMode.Write : RunMode.Judge, 1, Math.Max(1, chosen.Count), 0, delivery.Rows ?? 0));
        try
        {
            using var rented = await open.RentAsync(new KnownFile(delivery.Id, delivery.FileName, input.Profile.Reading.Kind ?? delivery.Kind ?? FileKind.Delimited, delivery.Size), input.Profile.Reading, cancel);
            using var place = await gate.EnterAsync(GatePlace.Jobs, rented.File.IsHeavy, cancel);
            var (file, passes) = (1, Math.Max(1, chosen.Count));
            var pass = await rented.File.ReadAsync(table => new RunPass(table, input, done => progress.Set(delivery.Id, new RunState(chosen.Count > 0 ? RunMode.Write : RunMode.Judge, file, passes, done, rented.File.RowCount))), cancel);
            var examined = new Examined(0, pass.MissingColumns, pass.MissingRules, prepared.GoneNames(version.Content), pass.DamagedCharacters, input.Outputs.Count, input.Broken(), version.Content.AlwaysAsk, isFirst) { Lists = pass.Others(version.Content) };
            var now = settings.Now(clock);
            var names = OutputNames.Of(input.Outputs, delivery.FileName, profile.Name, now);
            var heldBack = new OutputFile { Kind = OutputFileKind.HeldBack, FileName = OutputNames.Free(HeldBackCsv.NameFor(profile.Name, order.Language, now), [.. names.Values]) };
            var isBroken = RunJudge.Blocking(examined).Any();
            if (isBroken)
            {
                chosen.Clear();
            }

            files.Reserve(there.Where(old => chosen.Count == 0 || (old.OutputKey is { } key && !order.Outputs.Contains(key))).Select(old => old.FileName)); // these stay beside the new ones
            if (chosen.Count == 0)
            {
                await InTimeAsync(rented.File, table => CountWithRest(table, isBroken ? _ => pass.Count() : pass.Count), cancel); // without a column every row stays out, and no list helps with that
            }

            foreach (var (at, output) in chosen.Index())
            {
                file = at + 1;
                var target = files.Add(new OutputFile { Kind = OutputFileKind.Output, OutputKey = output.Key, Name = output.Name, FileName = names[output.Key] });
                await InTimeAsync(rented.File, at == 0
                    ? table => CountWithRest(table, rest => files.Note(target, pass.CountAndWrite(output, target, rest)))
                    : _ => files.Note(target, pass.Write(output, target)), cancel);
                if (pass.Report.Good == 0)
                {
                    files.DropOutputs();
                    break;
                }
            }

            pass.Fill(run);
            var reasons = RunJudge.Of(examined with { Good = run.Good, Replaced = pass.Replaced });
            run.Reasons = news is null ? reasons : [news, .. reasons];
            return (run, pass.Columns);

            // the rows that stay out are written down on the way
            void CountWithRest(SourceTable table, Action<Func<HeldBackCsv>> count)
            {
                var rest = (HeldBackCsv?)null;
                try
                {
                    count(() => rest = new HeldBackCsv(files.Add(heldBack), order.Language, table.Columns, pass.Fields));
                    heldBack.Rows = rest?.Rows ?? 0;
                }
                finally
                {
                    rest?.Dispose();
                }
            }
        }
        catch (ReadException ex)
        {
            run.Reasons = Stopped(CheckReason.Of(ex));
        }
        catch (UnreadableException ex)
        {
            run.Reasons = Stopped(CheckReason.Of(new DeliveryReason(ex.Trouble)));
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            run.Reasons = Stopped(CheckReason.Of(new DeliveryReason(FileTrouble.TooSlow)));
        }

        files.Drop();
        return (run, []);

        IReadOnlyList<CheckReason> Stopped(CheckReason reason) => news is null ? [reason] : [news, reason];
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
