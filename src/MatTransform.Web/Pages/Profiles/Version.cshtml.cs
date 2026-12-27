using MatTransform.Core;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Profiles;

/// <param name="Before">What the older version does there.</param>
/// <param name="After">What the newer one does.</param>
public sealed record ComparedPart(string Name, string Before, string After);

/// <summary>What is different between two versions, and the way back to an old one.</summary>
[SignedIn]
public sealed class VersionModel(VersionService versions) : PersonPage
{
    public VersionPair Pair { get; private set; } = null!;

    /// <summary>The version that somebody looks at.</summary>
    public int Number { get; private set; }

    public IReadOnlyList<ComparedPart> Parts { get; private set; } = [];

    public string Here => $"/profiles/{Pair.Profile}";

    /// <summary>The one beside it.</summary>
    public int With => Pair.Before.Line.Number == Number ? Pair.After.Line.Number : Pair.Before.Line.Number;

    /// <summary>The one that somebody could want back; nothing when it holds.</summary>
    public VersionSide? Older => new[] { Number, With }.Where(number => number != Pair.Current).Select(number => Pair.Before.Line.Number == number ? Pair.Before : Pair.After).FirstOrDefault();

    public bool MayEdit => Person.Can(Right.EditProfiles);

    public Task OnGetAsync(long id, int number, int? with) => LoadAsync(id, number, with);

    /// <param name="over">The version that holds as far as the page knows.</param>
    /// <param name="wanted">The version that is to hold again.</param>
    public async Task<IActionResult> OnPostRestoreAsync(long id, int number, int? with, int wanted, int over)
    {
        var made = 0;
        if (await TryAsync(async () => made = await versions.RestoreAsync(Person, id, wanted, over, Ct)))
        {
            Flash(made == over ? T("Bench.NothingNew", made) : T("Profiles.Restored", wanted, made));
            return Redirect($"/profiles/{id}");
        }

        await LoadAsync(id, number, with);
        return Page();
    }

    private async Task LoadAsync(long id, int number, int? with)
    {
        Pair = await versions.CompareAsync(Person, id, number, with, Ct);
        Number = number;
        var (before, after) = (new VersionText(Pair.Before.Content, Pair.Before.Words), new VersionText(Pair.After.Content, Pair.After.Words));
        Parts = [.. Pair.Changes.Select(change => new ComparedPart(VersionText.NameOf(change, Pair.After.Words, Pair.Before.Words), before.Of(change), after.Of(change)))];
    }
}
