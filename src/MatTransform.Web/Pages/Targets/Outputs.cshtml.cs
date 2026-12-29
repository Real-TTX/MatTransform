using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>The files that come out of a target.</summary>
[SignedIn]
public sealed class OutputsModel(TargetService targets, OutputService outputs) : SortedPage(targets)
{
    public Task<IActionResult> OnPostOrderAsync(long id) => SortAsync(id, () => outputs.OrderAsync(Person, id, Keys, Seen, Ct));
}
