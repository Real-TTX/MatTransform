namespace MatTransform.Infrastructure.Data;

/// <summary>The program cannot start with this database. The message is one sentence for whoever reads the log.</summary>
public sealed class DatabaseStartException(string message, Exception? inner = null) : Exception(message, inner);
