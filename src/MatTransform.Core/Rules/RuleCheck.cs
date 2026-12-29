using MatTransform.Core.Documents;
using MatTransform.Engine.Rules;

namespace MatTransform.Core.Rules;

/// <summary>Whether a rule may be stored. The steps come from a hidden field of the form, so anything may stand there.</summary>
public static class RuleCheck
{
    /// <param name="language">The one of the person who reads the message.</param>
    /// <returns>Only what belongs to the stage.</returns>
    /// <exception cref="RuleException">There are no steps and no rule, or one of them does nothing here.</exception>
    public static RuleContent Demand(RuleContent content, RuleStage stage, string language)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (stage.IsForRows())
        {
            return new RuleContent(Row: DemandRow(content.Row, stage, language));
        }

        if (content is not { Steps: { Count: > 0 } steps, Row: null })
        {
            throw new RuleException("Rule.NoSteps", "Steps");
        }

        if (steps.Count > Limits.StepsOfARule)
        {
            throw new RuleException("Rule.TooManySteps", "Steps", Limits.StepsOfARule);
        }

        foreach (var step in steps)
        {
            Demand(step, stage, language);
        }

        var after = new RuleContent(steps);
        Typed.Demand(after);
        return after;
    }

    private static RowRule DemandRow(RowRule? rule, RuleStage stage, string language)
    {
        if (rule is null or SavedRowRule || RowCatalog.Find(rule.GetType().Name, stage) is null)
        {
            throw new RuleException("Rule.NoRowRule", "Row");
        }

        _ = RowRuleInput.Fill(language, rule, _ => null).Read(stage, language, _ => null); // the same checks as in the form
        return rule with { Off = false };
    }

    private static void Demand(Step? step, RuleStage stage, string language)
    {
        if (step is AppendColumn or WhenEmptyColumn)
        {
            throw new RuleException("Step.Idle", "Steps");
        }

        if (step is null || !StepCatalog.Allows(RuleStage.Field, step))
        {
            throw new RuleException("Rule.StepNotHere", "Steps");
        }

        if (!StepCatalog.Allows(stage, step))
        {
            throw new RuleException("Rule.NotForAll", "Stage", EngineText.Line(language, step));
        }

        if (step is Translate { Words: var words } && words.Any(word => word is null))
        {
            throw new RuleException("Rule.NoWords", "Steps");
        }

        _ = StepInput.Of(language, step).Read(language); // the same checks as in the form of the step
    }
}
