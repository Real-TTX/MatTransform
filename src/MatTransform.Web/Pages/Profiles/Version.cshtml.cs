using MatTransform.Core;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Profiles;

/// <summary>What is different between two versions, and the way back to an old one.</summary>
[SignedIn]
public sealed class VersionModel(VersionService versions) : PersonPage
{
    public VersionPair Pair { get; private set; } = null!;

    /// <summary>The version that somebody looks at.</summary>
    public int Number { get; private set; }

    public ComparedTable Table => new(NameOf(Pair.Before), NameOf(Pair.After), ComparedPart.Of(Pair.Changes, new VersionText(Pair.Before.Content, Pair.Before.Words), Pair.Before.Words, new VersionText(Pair.After.Content, Pair.After.Words), Pair.After.Words), SubOf(Pair.Before), SubOf(Pair.After));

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
    }

    private static string NameOf(VersionSide side) => T("Profiles.Number", side.Line.Number);

    private static string SubOf(VersionSide side) => $"{PageTexts.TimeOf(side.Line.At)}, {PageTexts.AuthorOf(side.Line.AuthorName)}";
}
