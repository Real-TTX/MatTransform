using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>The dictionary: which column belongs to which field.</summary>
[SignedIn]
public sealed class WordsModel(TargetService targets) : SortedPage(targets)
{
    public Task<IActionResult> OnPostOrderAsync(long id) => SortAsync(id, () => Targets.OrderWordsAsync(Person, id, Keys, Seen, Ct));
}
