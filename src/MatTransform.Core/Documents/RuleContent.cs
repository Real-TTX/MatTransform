using MatTransform.Engine.Rules;

namespace MatTransform.Core.Documents;

/// <summary>What a saved rule does: steps for a value, or one rule for whole rows.</summary>
public sealed record RuleContent(IReadOnlyList<Step>? Steps = null, RowRule? Row = null);
