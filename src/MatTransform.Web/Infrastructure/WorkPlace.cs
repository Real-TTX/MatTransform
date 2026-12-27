using System.Text.RegularExpressions;
using MatTransform.Core.Bench;
using MatTransform.Engine.Running;

namespace MatTransform.Web.Infrastructure;

/// <summary>A place in the workbench that a form of another page asks for.</summary>
public static partial class WorkPlace
{
    public const string Reading = "reading";
    private const string Fields = "fields";

    /// <param name="field">The id of the field; nothing when it is about how the file is read.</param>
    public static string Of(string? field, int? row = null) => field is null ? Reading : $"{Fields}/{field}{(row is null ? "" : $"?row={row}")}";

    /// <summary>Where the rule stands.</summary>
    public static string Of(RulePlace rule, int? row = null) => BenchPlace.Of((rule ?? throw new ArgumentNullException(nameof(rule))).Stage, row).Address[1..];

    /// <summary>What a form has sent, as far as it is a place.</summary>
    public static string Read(string? sent) => sent is not null && Pattern().IsMatch(sent) ? sent : Fields;

    [GeneratedRegex(@"^(reading|output|(rows|result|fields/[A-Za-z0-9_-]+)(\?row=[0-9]{1,9})?)\z")]
    private static partial Regex Pattern();
}
