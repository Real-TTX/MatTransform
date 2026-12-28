using System.Net;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;
using Microsoft.AspNetCore.Html;

namespace MatTransform.Web.Infrastructure;

/// <summary>A step in a chain with the value behind it.</summary>
/// <param name="Key">Names the step, see <see cref="StepKeys"/>.</param>
/// <param name="Line">What it does, in words.</param>
public sealed record ChainLink(string Key, Step Step, string Line, Outcome? After);

/// <summary>A value and what each step makes of it, with the buttons to change the steps.</summary>
/// <param name="Start">The value in front of the first step; nothing without one.</param>
/// <param name="Here">The address that takes the form around the chain.</param>
public sealed record Chain(Outcome? Start, IReadOnlyList<ChainLink> Links, string Here);

/// <summary>The dialog in which a step is chosen.</summary>
/// <param name="Form">The id of the form below the dialog, which goes along.</param>
public sealed record StepChoice(IReadOnlyList<StepOffer> Offers, string Here, string Form);

/// <summary>The dialog with the settings of a step.</summary>
/// <param name="At">Its key in the chain; nothing for a new one.</param>
/// <param name="Tried">What it makes of some values.</param>
/// <param name="Problem">Why it cannot be tried yet.</param>
public sealed record StepForm(StepOffer Offer, StepInput Input, string? At, IReadOnlyList<TriedValue> Tried, string? Problem, string Here, string Form)
{
    /// <summary>The columns of the file, for the steps that need another one.</summary>
    public IReadOnlyList<Choice> Columns { get; init; } = [];

    /// <summary>The saved rules by their key.</summary>
    public IReadOnlyList<Choice> Rules { get; init; } = [];

    /// <summary>Why it was not stored.</summary>
    public string? Note { get; init; }

    /// <summary>What stands above it, when that is more than the name of the step.</summary>
    public string? Title { get; init; }

    /// <summary>The button beside the chain that has opened it, see <see cref="Pages.Workbench.IndexModel.By"/>.</summary>
    public string? By { get; init; }
}

/// <summary>How steps and values look.</summary>
public static class StepLook
{
    private static readonly char[] Blanks = [' ', '\t', '\u00A0', '\u202F'];

    public static string IconOf(Step step) => step switch
    {
        TidySpaces => "broom",
        RemoveText => "cut",
        CutOff => "crop",
        DigitsOnly => "filter",
        ReplaceText => "replace",
        ChangeCase => "change-case",
        PutInFront => "text-box",
        AppendColumn => "column-insert",
        Translate => "list",
        ReadNumber => "calculator",
        FirstNumber => "decimals-less",
        Calculate => "percent",
        RoundTo => "decimals-more",
        KeepBetween => "margins",
        ReadDate => "calendar",
        EmptyWhen or EmptyWhenGtinWrong => "clear-format",
        WhenEmpty => "fill",
        WhenEmptyColumn => "columns",
        FixedValue => "pin",
        ReadYesNo => "check-circle",
        _ => "wrench",
    };

    /// <summary>A value, or in red why there is none. A hint stands below its value.</summary>
    /// <param name="type">The type of the field it is in; nothing for a cell of the file.</param>
    /// <param name="inShort">Only a word or two about what is wrong: the same stands in many rows.</param>
    public static IHtmlContent Of(Outcome outcome, bool quoted = false, FieldType? type = null, bool inShort = false)
    {
        var (language, value) = (PageTexts.Language, outcome.Value);
        var problem = outcome.Problem is { } found ? WebUtility.HtmlEncode(inShort ? EngineText.InShort(language, found.Code) : EngineText.Of(language, found)) : null;
        if (outcome.Problem is { Blocks: true })
        {
            return new HtmlString($"<span class=\"tf-bad\">{problem}</span>");
        }

        var text = value.Kind switch
        {
            ValueKind.Empty => $"<span class=\"tf-empty\">{WebUtility.HtmlEncode(EngineText.Of(language, value))}</span>",
            ValueKind.Text => $"<span class=\"tf-value\">{(quoted ? TextCatalog.Get(language, "Value.Text", Marked(value.AsText())) : Marked(value.AsText()))}</span>",
            _ => WebUtility.HtmlEncode(EngineText.Of(language, value, type)),
        };
        return new HtmlString(problem is null ? text : $"{text} <small class=\"tf-warn\">{problem}</small>");
    }

    /// <summary>The class for a cell with a value: numbers stand below each other digit by digit, so that one too high is seen at once.</summary>
    public static string Side(FieldType? type) => type is { } known && TypedValue.IsNumber(known) ? "tf-right" : "";

    /// <summary>A text with a dot for each blank at its ends: nobody sees them otherwise.</summary>
    private static string Marked(string text)
    {
        var front = text.Length - text.TrimStart(Blanks).Length;
        var back = front == text.Length ? 0 : text.Length - text.TrimEnd(Blanks).Length;
        return Dots(front) + WebUtility.HtmlEncode(text[front..^back]) + Dots(back);
    }

    private static string Dots(int count) => count == 0 ? "" : $"<span class=\"tf-blank\">{new string('·', count)}</span>";
}
