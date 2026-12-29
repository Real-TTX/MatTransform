using MatTransform.Web.Infrastructure;

namespace MatTransform.Tests.Support;

/// <summary>The texts of the whole app, for tests that run without it.</summary>
internal static class AllTexts
{
    public static void Load()
    {
        TextCatalog.Add(typeof(MatTransform.Infrastructure.DependencyInjection).Assembly);
        TextCatalog.Add(typeof(SessionCookie).Assembly);
    }
}
