using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace MatTransform.Web.Infrastructure;

internal static class RateLimits
{
    public const string SignIn = "sign-in";

    /// <summary>For pages that send a mail to an address somebody has typed.</summary>
    public const string Mail = "mail";

    /// <summary>Counts what one address sends in a minute. Opening a page costs nothing.</summary>
    public static Func<HttpContext, RateLimitPartition<string>> PerAddress(int aMinute) => context => !HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetNoLimiter("read")
        : RateLimitPartition.GetFixedWindowLimiter(Source(ClientAddress.Of(context)),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = aMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

    /// <summary>An IPv6 connection has a whole network of addresses, so its first half counts.</summary>
    internal static string Source(IPAddress? address) => ClientAddress.Plain(address) switch
    {
        null => "unknown",
        { AddressFamily: AddressFamily.InterNetworkV6 } network => Convert.ToHexString(network.GetAddressBytes(), 0, 8),
        var plain => plain.ToString(),
    };
}
