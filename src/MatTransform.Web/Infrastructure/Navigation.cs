using MatTransform.Core.Accounts;

namespace MatTransform.Web.Infrastructure;

/// <summary>A step of the breadcrumb.</summary>
public sealed record Crumb(string Text, string Url);

public sealed record MenuItem(string Icon, string Text, string Url)
{
    public bool Holds(string path) => path == Url || path.StartsWith(Url + "/", StringComparison.Ordinal);
}

/// <summary>The menu: only what exists and what the person may use.</summary>
public sealed record Menu(IReadOnlyList<MenuItem> Items)
{
    public MenuItem? Active(string path) => Items.Where(item => item.Holds(path)).MaxBy(item => item.Url.Length);

    public static Menu For(Person person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return new Menu([new("home", PageTexts.Get("Nav.Home"), "/")]);
    }
}
