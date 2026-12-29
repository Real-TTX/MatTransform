using System.Globalization;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Rules;
using MatTransform.Web.Infrastructure;

namespace MatTransform.Web.Pages.Rules;

/// <summary>Steps that are built once and used in many profiles.</summary>
[SignedIn]
public sealed class IndexModel(RuleService rules) : PersonPage
{
    public IReadOnlyList<RuleLine> Rules { get; private set; } = [];

    public ToolbarModel Toolbar { get; private set; } = null!;

    public bool MayEdit => Person.Can(Right.EditProfiles);

    public async Task OnGetAsync()
    {
        var (all, search) = (await rules.ListAsync(Person, Ct), ListQuery.Text(Request, "q"));
        Rules = search is null ? all : [.. all.Where(line => Has(line.Name, search) || Has(Stage(line), search))];
        Toolbar = new ToolbarModel
        {
            Id = "rules",
            Action = "/rules",
            Label = T("Nav.Rules"),
            Search = search,
            SearchPlaceholder = T("Rules.Search"),
            Total = all.Count,
            Matching = Rules.Count,
            Noun = T("Nav.Rules"),
            NounOne = T("Rules.One"),
        };
    }

    /// <summary>What a rule works on.</summary>
    public static string Stage(RuleLine line) => EngineText.Of(PageTexts.Language, line.Stage);

    private static bool Has(string text, string search) => CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}
