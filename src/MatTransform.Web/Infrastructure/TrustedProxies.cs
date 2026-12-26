using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.HttpOverrides;

namespace MatTransform.Web.Infrastructure;

/// <summary>
/// Whose word counts for the address of the visitor: only that of the proxies named in the settings. Anybody else could write any address into the header and get around the
/// limits for wrong passwords.
/// </summary>
internal static class TrustedProxies
{
    public const string Variable = "MATTRANSFORM_TRUSTED_PROXIES";

    /// <summary>The first entry that cannot be read. The program does not start with one: the proxy would not be believed, and all visitors would look like one.</summary>
    public static string? FindWrong(string? configured) => Split(configured).FirstOrDefault(entry => Read(entry) is null);

    public static void Configure(ForwardedHeadersOptions options, string? configured)
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var network in Split(configured).Select(Read).OfType<System.Net.IPNetwork>())
        {
            options.KnownIPNetworks.Add(network);
        }

        // ASP.NET believes everybody when the list is empty
        options.ForwardedHeaders = options.KnownIPNetworks.Count == 0 ? ForwardedHeaders.None : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    }

    private static string[] Split(string? configured) => (configured ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static System.Net.IPNetwork? Read(string entry)
    {
        if (System.Net.IPNetwork.TryParse(entry, out var network))
        {
            return network;
        }

        // "10.1" would be read as 10.0.0.1, which nobody means
        return IPAddress.TryParse(entry, out var address) && (address.AddressFamily == AddressFamily.InterNetworkV6 || address.ToString() == entry)
            ? new System.Net.IPNetwork(address, address.GetAddressBytes().Length * 8) : null;
    }
}
