namespace MatTransform.Core;

/// <summary>Something the person can put right. <see cref="Key"/> names the text; <see cref="Field"/> the field of the form it belongs to.</summary>
public sealed class RuleException(string key, string? field = null, params object[] values) : Exception(key)
{
    public string Key { get; } = key;

    public string? Field { get; } = field;

    public IReadOnlyList<object> Values { get; } = values;

    /// <summary>Nothing is wrong yet, there is only something still to be typed. While somebody is typing nobody has to hear about it.</summary>
    public bool OnlyMissing { get; init; }
}

/// <summary>Somebody else has changed the same thing in the meantime.</summary>
public sealed class ConflictException(Exception? inner = null) : Exception("Changed by somebody else in the meantime.", inner);

/// <summary>It is not there, or it belongs to something else. The answer is the same: 404.</summary>
public sealed class NotFoundException() : Exception("Not found.");

/// <summary>The role does not allow it.</summary>
public sealed class ForbiddenException() : Exception("The role does not allow this.");
