using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace MatTransform.Web.Infrastructure;

internal static class RateLimits
{
    public const string SignIn = "sign-in";

    /// <summary>For pages that send a mail to an address somebody has typed.</summary>
    public const string Mail = "mail";

    public const string Upload = "upload";

    /// <summary>Counts what one account sends in a minute.</summary>
    public static Func<HttpContext, RateLimitPartition<string>> PerAccount(int aMinute) =>
        context => context.RequestServices.GetRequiredService<Visitor>().Person is { } person && HttpMethods.IsPost(context.Request.Method) ? Window($"account {person.Id}", aMinute) : RateLimitPartition.GetNoLimiter("read");

    /// <summary>Counts what one address sends in a minute. Opening a page costs nothing.</summary>
    public static Func<HttpContext, RateLimitPartition<string>> PerAddress(int aMinute) => context => !HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetNoLimiter("read")
        : Window(Source(ClientAddress.Of(context)), aMinute);

    /// <summary>An IPv6 connection has a whole network of addresses, so its first half counts.</summary>
    internal static string Source(IPAddress? address) => ClientAddress.Plain(address) switch
    {
        null => "unknown",
        { AddressFamily: AddressFamily.InterNetworkV6 } network => Convert.ToHexString(network.GetAddressBytes(), 0, 8),
        var plain => plain.ToString(),
    };

    private static RateLimitPartition<string> Window(string who, int aMinute) =>
        RateLimitPartition.GetFixedWindowLimiter(who, _ => new FixedWindowRateLimiterOptions { PermitLimit = aMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
}
