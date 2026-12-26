using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace MatTransform.Web.Infrastructure;

/// <summary>
/// Whose word counts for the address of the visitor: that of the proxy in front, which is in a private network. Anybody else could write any address into the header and
/// get around the limits for wrong passwords.
/// </summary>
internal static class TrustedProxies
{
    public const string Variable = "MATTRANSFORM_TRUSTED_PROXIES";

    private static readonly string[] Private = ["127.0.0.0/8", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7"];

    public static void Configure(ForwardedHeadersOptions options, string? configured)
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        foreach (var entry in string.IsNullOrWhiteSpace(configured) ? Private : configured.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            options.KnownIPNetworks.Add(entry.Contains('/', StringComparison.Ordinal) ? System.Net.IPNetwork.Parse(entry)
                : new System.Net.IPNetwork(IPAddress.Parse(entry), entry.Contains(':', StringComparison.Ordinal) ? 128 : 32));
        }
    }
}
