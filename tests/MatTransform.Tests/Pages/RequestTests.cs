using System.Net;
using MatTransform.Web.Infrastructure;
using MatTransform.Web.Pages.Account;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

namespace MatTransform.Tests.Pages;

/// <summary>What is read from a request: from where it comes and with which device.</summary>
public sealed class RequestTests
{
    static RequestTests() => TextCatalog.Add(typeof(Device).Assembly); // no app is running here that has read them

    [Theory]
    [InlineData("192.0.2.7", "::ffff:192.0.2.7", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("192.0.2.7", "192.0.2.8", false)]
    public void Tries_are_counted_for_the_network_somebody_has(string one, string other, bool same) =>
        Assert.Equal(same, RateLimits.Source(IPAddress.Parse(one)) == RateLimits.Source(IPAddress.Parse(other)));

    [Theory]
    [InlineData(null, "10.1.2.3", false)]
    [InlineData(null, "127.0.0.1", false)]
    [InlineData(" ", "10.1.2.3", false)]
    [InlineData("203.0.113.7, 198.51.100.0/24", "203.0.113.7", true)]
    [InlineData("203.0.113.7, 198.51.100.0/24", "198.51.100.200", true)]
    [InlineData("203.0.113.7, 198.51.100.0/24", "10.1.2.3", false)]
    [InlineData("2001:db8::1", "2001:db8::1", true)]
    public void Only_a_known_proxy_may_say_who_is_behind_it(string? configured, string address, bool believed)
    {
        var options = new ForwardedHeadersOptions();
        TrustedProxies.Configure(options, configured);
        Assert.Equal(believed, options.KnownIPNetworks.Any(network => network.Contains(IPAddress.Parse(address))));
        Assert.Empty(options.KnownProxies);

        // without a list ASP.NET would believe everybody
        Assert.Equal(options.KnownIPNetworks.Count > 0, options.ForwardedHeaders != ForwardedHeaders.None);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("203.0.113.7, 198.51.100.0/24;2001:db8::/32 ::1", null)]
    [InlineData("203.0.113.7, proxy", "proxy")]
    [InlineData("203.0.113", "203.0.113")]
    [InlineData("203.0.113.7/99", "203.0.113.7/99")]
    [InlineData("https://203.0.113.7", "https://203.0.113.7")]
    public void A_proxy_that_cannot_be_read_is_named(string? configured, string? wrong) => Assert.Equal(wrong, TrustedProxies.FindWrong(configured));

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 Edg/140.0.0.0", "Edge", "Windows", "monitor")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 27_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/27.0 Mobile/15E148 Safari/604.1", "Safari", "iPhone", "smartphone")]
    [InlineData("Mozilla/5.0 (Linux; Android 16) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36", "Chrome", "Android", "smartphone")]
    [InlineData("curl/8.0", "", "", "help-circle")]
    [InlineData(null, "", "", "help-circle")]
    public void A_device_has_a_name_somebody_recognises(string? agent, string browser, string system, string icon)
    {
        var device = Device.Of(agent);
        Assert.Contains(browser, device.Name, StringComparison.Ordinal);
        Assert.Contains(system, device.Name, StringComparison.Ordinal);
        Assert.NotEmpty(device.Name);
        Assert.Equal(icon, device.Icon);
    }
}
