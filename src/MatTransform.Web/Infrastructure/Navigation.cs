using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;

namespace MatTransform.Web.Infrastructure;

/// <summary>A step of the breadcrumb.</summary>
public sealed record Crumb(string Text, string Url);

/// <param name="Waiting">How much there waits for somebody.</param>
/// <param name="Primary">What people do most.</param>
public sealed record MenuItem(string Icon, string Text, string Url, int Waiting = 0, bool Primary = false)
{
    public bool Holds(string path) => path == Url || path.StartsWith(Url + "/", StringComparison.Ordinal);
}

/// <summary>Entries that belong together.</summary>
/// <param name="Title">What stands above them; the first group needs nothing.</param>
public sealed record MenuGroup(string? Title, IReadOnlyList<MenuItem> Items);

/// <summary>The menu: only what exists and what the person may use.</summary>
public sealed record Menu(IReadOnlyList<MenuGroup> Groups)
{
    public MenuItem? Active(string path) => Groups.SelectMany(group => group.Items).Where(item => item.Holds(path)).MaxBy(item => item.Url.Length);

    /// <param name="waiting">How many deliveries wait for somebody.</param>
    public static Menu For(Person person, int waiting = 0)
    {
        ArgumentNullException.ThrowIfNull(person);
        List<MenuItem> first = [new("home", PageTexts.Get("Nav.Home"), "/", waiting), new("box", PageTexts.Get("Nav.Deliveries"), "/deliveries")];
        if (person.Can(Right.Deliver))
        {
            first.Insert(0, new("upload", PageTexts.Get("Nav.Import"), "/import", Primary: true));
        }

        var groups = new List<MenuGroup>
        {
            new(null, first),
            new(PageTexts.Get("Nav.Build"), [new("layers", PageTexts.Get("Nav.Profiles"), "/profiles"), new("table", PageTexts.Get("Nav.Targets"), "/targets"), new("wrench", PageTexts.Get("Nav.Rules"), "/rules")]),
        };
        if (person.Can(Right.Manage))
        {
            groups.Add(new(PageTexts.Get("Nav.Manage"), [new("settings", PageTexts.Get("Nav.Settings"), "/settings")]));
        }

        return new Menu(groups);
    }
}
