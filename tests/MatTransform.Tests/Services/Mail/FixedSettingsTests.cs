using MatTransform.Core;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using MatTransform.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Mail;

/// <summary>An app whose address and mail server come from the variables of the installation.</summary>
public sealed class FixedApp(TestDatabases databases) : TestApp(databases)
{
    protected override void Extend(IWebHostBuilder host)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.UseSetting("MAT_PUBLIC_URL", PublicUrl).UseSetting("MATSMTP_HOST", "relay.example.com").UseSetting("MATSMTP_FROM", "prices@example.com");
    }
}

[Collection(DatabaseCollection.Name)]
public sealed class FixedSettingsTests(FixedApp app) : IClassFixture<FixedApp>
{
    [DbFact]
    public async Task What_the_installation_fixes_is_used_and_cannot_be_changed_in_the_app()
    {
        var admin = await app.AddPersonAsync("Fixed", AppRole.Administrator);
        Assert.Equal(new AddressView(TestApp.PublicUrl, true), await app.WithAsync(sp => sp.GetRequiredService<SettingService>().AddressAsync(admin)));
        var view = await app.WithAsync(sp => sp.GetRequiredService<MailConnection>().GetAsync(admin));
        Assert.Equal(new MailView(new MailServer("relay.example.com", 2025, null, null, "prices@example.com"), false, true, 0, null, 0), view);
        Assert.True(await app.WithAsync(sp => sp.GetRequiredService<MailQueue>().CanLinkAsync()));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<SettingService>().SaveAddressAsync(admin, "https://other.example.com")));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<MailConnection>().SaveAsync(admin, new MailInput("smtp.example.com", 25, null, null, "a@example.com"))));
    }

    [Theory]
    [InlineData("MAT_PUBLIC_URL", "falkner")]
    [InlineData("MAT_PUBLIC_URL", "ftp://falkner.example")]
    [InlineData("MAT_PUBLIC_URL", "https://falkner.example?x=1")]
    [InlineData("MATSMTP_PORT", "many")]
    [InlineData("MATSMTP_PORT", "0")]
    [InlineData("MATSMTP_TLS", "perhaps")]
    [InlineData("MATSMTP_FROM", "nobody")]
    public void A_wrong_variable_is_named_and_its_value_is_not(string variable, string value)
    {
        var wrong = Assert.Throws<FixedSettingException>(() => Read(("MATSMTP_HOST", "relay.example.com"), ("MATSMTP_FROM", "prices@example.com"), (variable, value)));
        Assert.StartsWith(variable, wrong.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, wrong.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_variables_are_read_as_they_are_meant()
    {
        Assert.Equal((null, null, null), Read(("MAT_PUBLIC_URL", " "), ("MATSMTP_HOST", "")) is var none ? (none.PublicUrl, none.Mail, none.MailFolder) : default);
        Assert.Equal("https://example.com/prices", Read(("MAT_PUBLIC_URL", " https://Example.com/prices/ ")).PublicUrl);
        Assert.Equal(new MailServer("relay.example.com", 465, "post", "a b", "prices@example.com", MailSecurity.Tls),
            Read(("MATSMTP_HOST", "relay.example.com"), ("MATSMTP_PORT", "465"), ("MATSMTP_USERNAME", "post"), ("MATSMTP_PASSWORD", "a b\n"), ("MATSMTP_FROM", "prices@example.com"), ("MATSMTP_TLS", "TLS")).Mail);
        Assert.Equal("mails", Read(("Mail:Folder", "mails")).Mail!.Host);
    }

    [Fact]
    public async Task In_development_every_mail_becomes_a_file()
    {
        var folder = Path.Combine(Path.GetTempPath(), "mattransform-tests", Guid.NewGuid().ToString("N"));
        await new FolderTransport().SendAsync(Read(("Mail:Folder", folder)).Mail!, new Letter("7", "ada@example.com", "Ada", "Subject", "Text", "<p>Text</p>"), CancellationToken.None);
        Assert.Contains("To: Ada <ada@example.com>\nSubject: Subject", await File.ReadAllTextAsync(Path.Combine(folder, "7.txt")), StringComparison.Ordinal);
        Assert.Equal("<p>Text</p>", await File.ReadAllTextAsync(Path.Combine(folder, "7.html")));
        Directory.Delete(folder, true);
    }

    private static FixedSettings Read(params (string Name, string Value)[] variables)
    {
        var all = variables.GroupBy(variable => variable.Name).Select(group => KeyValuePair.Create(group.Key, (string?)group.Last().Value));
        return FixedSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(all).Build());
    }
}
