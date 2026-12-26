namespace MatTransform.Infrastructure.Data;

/// <summary>A newer version of the program has used this database. Going on could damage what this version does not know.</summary>
public sealed class NewerDatabaseException(string change)
    : Exception($"The database is newer than this program: it already has the change {change}. Nothing was changed. Start the newer version again.");
