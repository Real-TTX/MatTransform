using System.Net;

namespace MatTransform.Web.Infrastructure;

internal static class ClientAddress
{
    /// <summary>From where a request comes. An address like 192.0.2.7 arrives as ::ffff:192.0.2.7, because the server listens for both kinds at once.</summary>
    public static IPAddress? Of(HttpContext context) => Plain(context.Connection.RemoteIpAddress);

    public static IPAddress? Plain(IPAddress? address) => address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
}
