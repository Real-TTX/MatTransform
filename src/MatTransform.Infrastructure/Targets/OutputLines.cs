using MatTransform.Core.Targets;
using MatTransform.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatTransform.Infrastructure.Targets;

/// <summary>An output in a list.</summary>
/// <param name="Fields">How many there are in the file.</param>
public sealed record OutputLine(long Id, long TargetId, string Key, string Name, OutputKind Format, int Fields);

/// <summary>Reads lists of outputs without their templates, which may be long.</summary>
internal static class OutputLines
{
    /// <param name="target">Only the outputs of this one.</param>
    public static async Task<IReadOnlyList<OutputLine>> ReadAsync(AppDbContext db, long? target, CancellationToken cancel)
    {
        var rows = await db.Database.SqlQuery<Row>($"""
            select o."Id", o."TargetId", o."Key", o."Name", o."Content"->'format'->>'format' as "Format",
                case when (o."Content"->>'allOtherFields')::boolean then json_array_length(t."Fields"->'rows') else json_array_length(o."Content"->'fields') end as "Fields"
            from "TargetOutput" o join "Target" t on t."Id" = o."TargetId"
            where {target}::bigint is null or o."TargetId" = {target}
            order by o."Place", o."Id"
            """).ToListAsync(cancel);
        return [.. rows.Select(row => new OutputLine(row.Id, row.TargetId, row.Key, row.Name, Enum.Parse<OutputKind>(row.Format, ignoreCase: true), row.Fields))];
    }

    private sealed record Row(long Id, long TargetId, string Key, string Name, string Format, int Fields);
}
