using MatTransform.Core.Bench;
using MatTransform.Core.Deliveries;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MatTransform.Web.Pages.Workbench;

/// <summary>What the station for the output does: which files come out, and saving the profile.</summary>
public sealed partial class IndexModel
{
    /// <summary>The keys of the files that somebody wants.</summary>
    [BindProperty]
    public List<string> Outputs { get; set; } = [];

    /// <summary>The next list waits for a person, also when nothing speaks against it.</summary>
    [BindProperty]
    public bool? AlwaysAsk { get; set; }

    /// <summary>What the numbers on the page belong to, see <see cref="RunInput.Seen"/>.</summary>
    [BindProperty]
    public string? Seen { get; set; }

    /// <summary>The version of somebody else that is to be replaced.</summary>
    [BindProperty]
    public int? Over { get; set; }

    /// <summary>Whoever comes back to a page of a draft that is saved by now goes on where it has gone.</summary>
    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var done = await next();
        if (done is { Exception: NotFoundException, ExceptionHandled: false } && await saver.FindSavedAsync(Person, Draft, Ct) is { } saved)
        {
            Flash(T("Bench.SavedBefore", saved.Number));
            (done.ExceptionHandled, done.Result) = (true, Redirect(AddressOf(saved)));
        }
    }

    public Task<IActionResult> OnPostOutputsAsync() => DoAsync(() => bench.SetOutputsAsync(Person, Draft, Revision, Outputs, Ct, AlwaysAsk));

    /// <param name="putOut">The files are to be written too.</param>
    public async Task<IActionResult> OnPostSaveAsync(bool putOut)
    {
        SavedProfile? saved = null;
        if (await TryAsync(async () => saved = await saver.SaveAsync(Person, Draft, new SaveOrder(Revision, putOut, Seen, Over), Ct)))
        {
            Flash(T(saved!.IsNew ? "Bench.SavedAs" : "Bench.NothingNew", saved.Number));
            return Redirect(AddressOf(saved));
        }

        return await ShowAsync();
    }

    /// <summary>Goes back to the version that holds.</summary>
    public async Task<IActionResult> OnPostDiscardAsync()
    {
        var number = 0;
        if (await TryAsync(async () => number = await opener.DiscardAsync(Person, Draft, Revision, Ct)))
        {
            Flash(T("Bench.Discarded", number));
            return Redirect(AddressOf(Place));
        }

        return await ShowAsync();
    }

    private static string AddressOf(SavedProfile saved) => saved.Delivery is { } delivery ? $"/deliveries/{delivery}" : "/deliveries";
}
