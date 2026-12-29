using MatTransform.Core.Documents;
using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>The fields of a target under their headings, in the order in which they stand everywhere.</summary>
[SignedIn]
public sealed class FieldsModel(TargetService targets) : SortedPage(targets)
{
    [BindProperty]
    public FieldGroup Group { get; set; }

    public Task<IActionResult> OnPostOrderAsync(long id) => SortAsync(id, () => Targets.OrderFieldsAsync(Person, id, Group, Keys, Seen, Ct));
}
