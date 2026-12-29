using System.Reflection;
using MatTransform.Core.Accounts;

namespace MatTransform.Web.Infrastructure;

/// <summary>Who is behind the request.</summary>
public sealed class Visitor
{
    public Session? Session { get; internal set; }

    public Person? Person => Session?.Person;

    /// <summary>The password was right, and the code is still missing. Then nobody is signed in.</summary>
    public HalfSession? Half { get; internal set; }

    /// <summary>The form that was sent belongs to somebody else, see <see cref="FormOwner"/>.</summary>
    internal bool HasFormOfAnother { get; set; }
}

/// <summary>The version of the program, as it is shown.</summary>
public static class AppVersion
{
    public static string Current { get; } = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    /// <summary>Who makes it, from Directory.Build.props.</summary>
    public static string Publisher { get; } = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "";
}
