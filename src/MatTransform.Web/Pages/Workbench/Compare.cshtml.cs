using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Web.Infrastructure;
using MatTransform.Web.Pages.Profiles;

namespace MatTransform.Web.Pages.Workbench;

/// <summary>Somebody else has saved in the meantime: what holds now, beside the changes of the person who looks.</summary>
[Needs(Right.EditProfiles)]
public sealed class CompareModel(VersionService versions) : PersonPage
{
    public DraftPair Pair { get; private set; } = null!;

    public ComparedTable Table => new(
        T("Profiles.Compare.By", Pair.Saved.Line.Number, Pair.Saved.Line.AuthorName),
        T("Profiles.Compare.Mine"),
        ComparedPart.Of(Pair.Changes, new VersionText(Pair.Saved.Content, Pair.Saved.Words), Pair.Saved.Words, new VersionText(Pair.Mine, Pair.Words), Pair.Words));

    public async Task OnGetAsync(long draft) => Pair = await versions.CompareDraftAsync(Person, draft, Ct);
}
