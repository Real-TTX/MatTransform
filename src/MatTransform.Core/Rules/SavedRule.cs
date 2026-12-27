using MatTransform.Core.Common;
using MatTransform.Core.Documents;

namespace MatTransform.Core.Rules;

/// <summary>What a rule works on. The numbers are stored.</summary>
public enum RuleStage
{
    /// <summary>The value of one field.</summary>
    Field = 0,

    /// <summary>The values of all text fields, before the steps of each field.</summary>
    Shared = 1,

    /// <summary>The rows of the file.</summary>
    Rows = 2,

    /// <summary>The finished rows. The rule speaks of fields, so it belongs to one target.</summary>
    Result = 3,
}

/// <summary>Steps, or a rule for whole rows, that are built once and used in many profiles.</summary>
public class SavedRule : AuditableEntity
{
    public string Key { get; set; } = Keys.New();
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string? Description { get; set; }
    public RuleStage Stage { get; set; }

    /// <summary>The target whose fields it speaks of, for <see cref="RuleStage.Result"/>.</summary>
    public long? TargetId { get; set; }
    public RuleContent Content { get; set; } = new([]);
    public int Format { get; set; } = EngineJson.Format;

    /// <summary>What the rule is tried with, a value in each line.</summary>
    public string? TestValues { get; set; }
    public uint Version { get; set; }
}

/// <summary>The form of a rule.</summary>
/// <param name="TargetId">The target, for <see cref="RuleStage.Result"/>.</param>
public sealed record RuleInput(string? Name, RuleStage Stage, string? Description, RuleContent Content, string? TestValues, uint Version = 0, long? TargetId = null);
