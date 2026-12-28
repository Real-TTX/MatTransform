namespace MatTransform.Web.Infrastructure;

/// <summary>What is asked before something goes.</summary>
/// <param name="Text">What else goes with it. Nothing when it cannot go: then nobody is asked, and the page says why at once.</param>
public sealed record DeleteQuestion(string Name, string? Text);

/// <summary>The buttons below a form: save, back and at the right delete.</summary>
/// <param name="Here">The address of the page, which takes the form.</param>
/// <param name="Next">There is another one behind it, and somebody may want to go through all of them.</param>
/// <param name="Delete">Nothing while there is nothing to delete.</param>
public sealed record FormButtons(string Here, string Back, bool Next = false, DeleteQuestion? Delete = null);

/// <summary>Choices for a select.</summary>
public static class Choices
{
    /// <summary>All values of a choice of the engine, with its texts.</summary>
    public static IReadOnlyList<Choice> Of<T>()
        where T : struct, Enum => [.. Enum.GetValues<T>().Select(value => new Choice(value.ToString(), EngineText.Of(PageTexts.Language, value)))];

    /// <summary>A yes or a no that stands for two things.</summary>
    public static IReadOnlyList<Choice> Either(string no, string yes) => [new(bool.FalseString, no), new(bool.TrueString, yes)];
}

/// <summary>The file that a form makes.</summary>
/// <param name="Problem">Why there is none yet.</param>
/// <param name="Waiting">Something is still to be typed: the last file stays until then.</param>
public sealed record FormPreview(Core.Targets.OutputPreview? File, string? Problem, Core.Targets.OutputKind Kind, bool Waiting = false);
