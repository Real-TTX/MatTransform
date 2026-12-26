using MatTransform.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatTransform.Infrastructure.Data;

/// <summary>Stores what the engine works with as text, always in the same way.</summary>
internal static class Documents
{
    /// <summary>The type is json and not jsonb: that one sorts the names, and two texts could not be compared any more.</summary>
    public static PropertyBuilder<T> AsDocument<T>(this PropertyBuilder<T> property)
        where T : class?
    {
        ArgumentNullException.ThrowIfNull(property);
        return property.HasColumnType("json").HasConversion(
            document => EngineJson.Write(document),
            text => EngineJson.Read<T>(text),
            new ValueComparer<T>((one, other) => EngineJson.Write(one) == EngineJson.Write(other), document => EngineJson.Write(document).GetHashCode(StringComparison.Ordinal), document => document)); // a document is never changed, a new one takes its place
    }
}
