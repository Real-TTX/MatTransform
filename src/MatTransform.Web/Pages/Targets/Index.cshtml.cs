using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Targets;

/// <summary>What price lists are turned into.</summary>
[SignedIn]
public sealed class IndexModel(TargetService targets) : PersonPage
{
    public IReadOnlyList<TargetLine> Targets { get; private set; } = [];

    public bool MayEdit => Person.Can(Right.EditProfiles);

    public async Task OnGetAsync() => Targets = await targets.ListAsync(Person, Ct);

    /// <summary>Like "27 Felder · Webshop, Kasse, Archiv".</summary>
    public static string Sum(TargetLine line, PageTexts texts) =>
        $"{texts.Count(line.Fields, "Targets.Count")} · {(line.Outputs.Count == 0 ? texts["Targets.NoOutput"] : string.Join(", ", line.Outputs))}";
}
