using System.ComponentModel.DataAnnotations;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Targets;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Targets;

/// <summary>A page about one target. Its tabs stand in _LayoutTarget.</summary>
public abstract class TargetPage(TargetService targets) : PersonPage
{
    protected TargetService Targets { get; } = targets;

    public TargetView Target { get; private set; } = null!;

    public string Here => $"/targets/{Target.Id}";

    public bool MayEdit => Person.Can(Right.EditProfiles);

    protected async Task LoadAsync(long id) => Target = await Targets.GetAsync(Person, id, Ct);
}

/// <summary>A tab with a list that is sorted by hand.</summary>
public abstract class SortedPage(TargetService targets) : TargetPage(targets)
{
    /// <summary>The order that somebody has made.</summary>
    [BindProperty]
    public List<string> Keys { get; set; } = [];

    /// <summary>What the list was before.</summary>
    [BindProperty]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string Seen { get; set; } = "";

    public Task OnGetAsync(long id) => LoadAsync(id);

    /// <summary>The page once more: with the new order, or with the one that somebody else has made and a word about it.</summary>
    protected async Task<IActionResult> SortAsync(long id, Func<Task> sort)
    {
        await TryAsync(sort);
        await LoadAsync(id);
        return Page();
    }
}
