using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace MatTransform.Web.Infrastructure;

internal static class RateLimits
{
    public const string SignIn = "sign-in";

    /// <summary>Counts the tries of one address. Opening a page costs nothing.</summary>
    public static RateLimitPartition<string> PerAddress(HttpContext context) => !HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetNoLimiter("read")
        : RateLimitPartition.GetFixedWindowLimiter(Source(ClientAddress.Of(context)),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = Limits.SignInsAMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

    /// <summary>An IPv6 connection has a whole network of addresses, so its first half counts.</summary>
    internal static string Source(IPAddress? address) => ClientAddress.Plain(address) switch
    {
        null => "unknown",
        { AddressFamily: AddressFamily.InterNetworkV6 } network => Convert.ToHexString(network.GetAddressBytes(), 0, 8),
        var plain => plain.ToString(),
    };
}
