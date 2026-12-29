using System.Globalization;
using MatTransform.Core.Deliveries;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Tests.Support;

/// <summary>Deliveries that have gone out already, without calculating each of them.</summary>
internal static class ManyDeliveries
{
    /// <summary>Copies a delivery with its run and its files.</summary>
    /// <param name="hours">How much later than the original the first one went out. Each of the others is one hour newer than the one before.</param>
    /// <param name="hash">The fingerprint of the list they came from; the one of the original when it is nothing.</param>
    /// <returns>The numbers, the oldest first.</returns>
    public static async Task<List<long>> CopyAsync(this TestApp app, long delivery, int count, int hours = 1, string? hash = null)
    {
        var ids = await app.WithDbAsync(async db =>
        {
            await using var work = await db.Database.BeginTransactionAsync();
            var added = await db.Database.SqlQuery<long>($"""
                insert into "Delivery" overriding system value select (jsonb_populate_record(one, jsonb_build_object('Id', nextval(pg_get_serial_sequence('"Delivery"', 'Id')), 'RunId', null, 'WrittenRunId', null, 'Sha256', coalesce({hash}, one."Sha256")))).*
                from "Delivery" one, generate_series(1, {count}) where one."Id" = {delivery} returning "Id" as "Value"
                """).ToListAsync();
            added.Sort();
            await db.Database.ExecuteSqlAsync($"""
                with made as (insert into "DeliveryRun" overriding system value select (jsonb_populate_record(run, jsonb_build_object('Id', nextval(pg_get_serial_sequence('"DeliveryRun"', 'Id')), 'DeliveryId', copy.id, 'EndedAt', run."EndedAt" + make_interval(hours => {hours} + copy.place::int - 1)))).*
                  from "DeliveryRun" run, unnest({added}) with ordinality as copy(id, place) where run."Id" = (select "WrittenRunId" from "Delivery" where "Id" = {delivery}) returning "Id", "DeliveryId")
                select 1 from made
                """);
            await db.Database.ExecuteSqlAsync($"""update "Delivery" set "RunId" = run."Id", "WrittenRunId" = run."Id" from "DeliveryRun" run where run."DeliveryId" = "Delivery"."Id" and "Delivery"."Id" = any({added})""");
            await db.Database.ExecuteSqlAsync($"""
                insert into "OutputFile" overriding system value select (jsonb_populate_record(file, jsonb_build_object('Id', nextval(pg_get_serial_sequence('"OutputFile"', 'Id')), 'RunId', run."Id"))).*
                from "OutputFile" file join "DeliveryRun" run on run."DeliveryId" = any({added}) where file."RunId" = (select "WrittenRunId" from "Delivery" where "Id" = {delivery})
                """);
            await work.CommitAsync();
            return added;
        });
        var files = Directory.GetFiles(app.FolderOf(delivery));
        foreach (var id in ids)
        {
            var folder = Directory.CreateDirectory(app.FolderOf(id)).FullName;
            foreach (var file in files)
            {
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
            }
        }

        return ids;
    }

    /// <summary>Where the files of a delivery lie.</summary>
    public static string FolderOf(this TestApp app, long delivery) =>
        Path.Combine(app.DataFolder, "files", (delivery / 1000).ToString(CultureInfo.InvariantCulture), delivery.ToString(CultureInfo.InvariantCulture));

    public static Task StateAsync(this TestApp app, long delivery, DeliveryState state) => app.WithDbAsync(db => db.Deliveries.Where(x => x.Id == delivery).ExecuteUpdateAsync(set => set.SetProperty(x => x.State, state)));
}
