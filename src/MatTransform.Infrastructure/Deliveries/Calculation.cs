using System.Globalization;
using System.Text.RegularExpressions;
using MatTransform.Core;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Profiles;
using MatTransform.Engine.Reading;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Deliveries;

/// <summary>What became of a list.</summary>
/// <param name="Columns">The columns as the profile reads them; nothing when it cannot.</param>
/// <param name="Last">The run it was compared with.</param>
internal sealed record Calculated(DeliveryRun Run, IReadOnlyList<FoundColumn>? Columns, long? Last);

/// <summary>
/// Takes a whole list through its profile: once to see what comes of it, and once more for every file that is wanted. Files that nobody has asked for are only written when
/// <see cref="RunJudge.MayGo"/> says so. It changes nothing.
/// </summary>
internal sealed class Calculation(AppDbContext db, OpenFiles open, RunGate gate, RunInputs inputs, RunProgress progress, FixedSettings settings, TimeProvider clock)
{
    /// <param name="files">Gets the files. It stays empty when they were not wanted, or when something speaks against them.</param>
    public async Task<Calculated> RunAsync(Delivery delivery, SupplierProfile profile, ProfileVersion version, RunOrder order, MadeFiles files, CancellationToken cancel)
    {
        var prepared = await inputs.BuildAsync(version.Content, delivery.Answers, cancel);
        var input = prepared.Input;
        var run = new DeliveryRun { DeliveryId = delivery.Id, VersionId = version.Id, VersionNumber = version.Number, Input = input, Seen = input.Seen(), Order = order, Supplier = profile.Name };
        var last = await LastOutput.OfAsync(db, profile.Id, delivery.Id, cancel);
        var basis = (await inputs.BuildAsync(version.Content, cancel)).Input.Basis();
        var earlier = last.Run is null || delivery.WrittenRunId is not null ? null : await EarlierAsync(delivery, profile.Id, last.Run, cancel);
        var changed = order.Seen is { } seen && seen != run.Seen;
        CheckReason? news = order.Version is { } known && known != version.Number ? new(CheckCode.NewVersion, version.Number.ToString(CultureInfo.InvariantCulture)) : changed ? new(CheckCode.Changed) : null;
        var chosen = order.Mode == RunMode.Write && !changed ? input.Outputs.Where(output => order.Outputs.Contains(output.Key)).ToList() : [];
        var there = await db.Files.Where(x => x.RunId == delivery.WrittenRunId).Select(x => new { x.OutputKey, x.FileName }).ToListAsync(cancel);
        IReadOnlyList<FoundColumn>? columns = null;
        Show(1, 0, delivery.Rows ?? 0);
        try
        {
            using var rented = await open.RentAsync(new KnownFile(delivery.Id, delivery.FileName, input.Profile.Reading.Kind ?? delivery.Kind ?? FileKind.Delimited, delivery.Size), input.Profile.Reading, cancel);
            using var place = await gate.EnterAsync(GatePlace.Jobs, rented.File.IsHeavy, cancel);
            var file = 1;
            var pass = await rented.File.ReadAsync(table =>
            {
                columns = FoundList.Of(table).Columns;
                return new RunPass(table, input, done => Show(file, done, rented.File.RowCount), last.Run?.Articles);
            }, cancel);
            var examined = prepared.Examine(version.Content, pass.MissingColumns, pass.MissingRules, pass.DamagedCharacters, last.IsFirst) with { Lists = pass.Others(version.Content), IsAlone = last.Run is not { Levels.Count: > 0 } && delivery.WrittenRunId is null, IsBeforeUpdate = last.Run is not null };
            if (pass.MissingColumns.Count > 0) // every row would lack it, and no number would tell anything
            {
                run.Reasons = WithWay(RunJudge.Of(examined));
                return new Calculated(run, columns, last.Run?.Id);
            }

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
                await InTimeAsync(rented.File, table => CountWithRest(table, pass.Count), cancel);
                Judge();
                if (order.ByItself && delivery.WrittenRunId is null && RunJudge.MayGo(order, run.Reasons, last.Run?.Reasons)) // what has gone out is only replaced by a person
                {
                    chosen = [.. input.Outputs];
                    foreach (var (at, output) in chosen.Index())
                    {
                        file = at + 1;
                        var target = Begin(output);
                        await InTimeAsync(rented.File, _ => files.Note(target, pass.Write(output, target)), cancel);
                    }
                }

                return new Calculated(run, columns, last.Run?.Id);
            }

            foreach (var (at, output) in chosen.Index())
            {
                file = at + 1;
                var target = Begin(output);
                await InTimeAsync(rented.File, at == 0
                    ? table => CountWithRest(table, rest => files.Note(target, pass.CountAndWrite(output, target, rest)))
                    : _ => files.Note(target, pass.Write(output, target)), cancel);
                if (pass.Report.Good == 0)
                {
                    files.DropOutputs();
                    break;
                }
            }

            Judge();
            return new Calculated(run, columns, last.Run?.Id);

            StagedFile Begin(RunOutput output) => files.Add(new OutputFile { Kind = OutputFileKind.Output, OutputKey = output.Key, Name = output.Name, FileName = names[output.Key] });

            void Judge()
            {
                pass.Fill(run);
                run.Reasons = WithWay(RunJudge.Of(examined with
                {
                    Good = run.Good,
                    IsAllLeftOut = run.Read > 0 && run.Dropped == run.Read,
                    Replaced = pass.Replaced,
                    Odd = last.Run is { Levels.Count: > 0 } before && !isBroken && run.Good > 0 ? [.. pass.Compare(before, run, basis, profile.Name), .. earlier is null ? [] : new[] { earlier }] : [],
                }));
            }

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
            run.Reasons = WithWay([CheckReason.Of(ex)]);
        }
        catch (UnreadableException ex)
        {
            run.Reasons = WithWay([CheckReason.Of(new DeliveryReason(ex.Trouble))]);
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            run.Reasons = WithWay([CheckReason.Of(new DeliveryReason(FileTrouble.TooSlow))]);
        }

        files.Drop();
        return new Calculated(run, null, last.Run?.Id);

        void Show(int file, int done, int rows) => progress.Set(delivery.Id, new RunState(chosen.Count > 0 ? RunMode.Write : RunMode.Judge, file, Math.Max(1, chosen.Count), done, rows));

        // whoever finds a list waiting has to read why, also when nothing speaks against it
        IReadOnlyList<CheckReason> WithWay(IReadOnlyList<CheckReason> reasons)
        {
            var isAsked = order.Mode == RunMode.Judge && (!order.ByItself || delivery.WrittenRunId is not null);
            var way = news ?? (isAsked && reasons.All(reason => reason.IsHint || reason.Code == CheckCode.KnownLists) ? new CheckReason(order.Because ?? CheckCode.Recalculated) : null);
            return way is null ? reasons : [.. reasons.Append(way).OrderBy(reason => reason.Rank)];
        }
    }

    /// <summary>Somebody has taken last month's file once more: its prices were replaced by newer ones in the meantime. The file that went out last may come again, nothing changes with it.</summary>
    private async Task<CheckReason?> EarlierAsync(Delivery delivery, long profile, DeliveryRun last, CancellationToken cancel)
    {
        var same = await LastOutput.Of(db, profile, delivery.Id).Where(one => db.Deliveries.Any(x => x.Id == one.DeliveryId && x.Sha256 == delivery.Sha256))
            .OrderByDescending(one => one.EndedAt).ThenByDescending(one => one.Id).Select(one => new { one.Id, one.DeliveryId, one.EndedAt }).FirstOrDefaultAsync(cancel);
        if (same?.Id == last.Id)
        {
            return null;
        }

        var past = same is null ? await db.PastLists.Where(x => x.ProfileId == profile && x.Sha256 == delivery.Sha256).Select(x => (DateTime?)x.At).SingleOrDefaultAsync(cancel) : null; // its delivery was too old to be kept
        return (same?.EndedAt ?? past) is { } at ? CheckReason.Earlier(DateOnly.FromDateTime(settings.Local(at)), same?.DeliveryId, DateOnly.FromDateTime(settings.Now(clock))) : null;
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
