using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using MatTransform.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Settings;

[Collection(DatabaseCollection.Name)]
public sealed class SettingTests(TestApp app) : IClassFixture<TestApp>
{
    [DbFact]
    public async Task The_address_is_saved_the_way_links_need_it_and_can_be_taken_away()
    {
        var admin = await app.AddPersonAsync("Address", AppRole.Administrator);
        await SaveAsync(admin, " https://Prices.example.com/ ");
        Assert.Equal(new AddressView("https://prices.example.com", false), await AddressAsync(admin));
        await SaveAsync(admin, "https://prices.example.com"); // the same one is no change
        await SaveAsync(admin, "prices.example.com"); // neither is it without the beginning
        Assert.False(await app.WithAsync(sp => sp.GetRequiredService<MailQueue>().CanLinkAsync())); // an address alone sends no mail
        await SaveAsync(admin, "");
        Assert.Null((await AddressAsync(admin)).Url);
        Assert.Equal(["https://prices.example.com", "–"], (await app.LogAsync()).Where(line => line.Action == LogAction.AddressChanged).Select(line => line.Values[0]));
    }

    [DbTheory]
    [InlineData("prices")]
    [InlineData("prices example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("javascript:alert(document.cookie)")]
    [InlineData("https://user:secret@prices.example.com")]
    [InlineData("https://prices.example.com/?next=1")]
    [InlineData("https://prices.example.com/#top")]
    public async Task What_is_no_address_for_a_link_is_refused(string url)
    {
        var admin = await app.AddPersonAsync("Refuse" + Guid.NewGuid().ToString("N")[..6], AppRole.Administrator);
        var refused = await Assert.ThrowsAsync<RuleException>(() => SaveAsync(admin, url));
        Assert.Equal(("Rule.Url", "Address"), (refused.Key, refused.Field));
    }

    [DbFact]
    public async Task The_numbers_of_the_system_are_for_administrators()
    {
        var (admin, editor) = (await app.AddPersonAsync("Numbers", AppRole.Administrator), await app.AddPersonAsync("Editor", AppRole.Editor));
        var numbers = await app.WithAsync(sp => sp.GetRequiredService<SettingService>().NumbersAsync(admin));
        Assert.Matches("^PostgreSQL \\d+", numbers.Database);
        Assert.True(numbers is { DatabaseSize: > 1_000_000, FreeSpace: > 0 });
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<SettingService>().NumbersAsync(editor)));
        await Assert.ThrowsAsync<ForbiddenException>(() => AddressAsync(editor));
        await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(editor, "https://prices.example.com"));
    }

    private Task<AddressView> AddressAsync(Person actor) => app.WithAsync(sp => sp.GetRequiredService<SettingService>().AddressAsync(actor));

    private Task SaveAsync(Person actor, string url) => app.WithAsync(sp => sp.GetRequiredService<SettingService>().SaveAddressAsync(actor, url));
}
