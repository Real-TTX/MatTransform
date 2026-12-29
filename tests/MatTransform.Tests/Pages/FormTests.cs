using MatTransform.Tests.Support;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Pages;

/// <summary>An app in which something can happen while the form of a request is still on its way.</summary>
public sealed class SlowApp(TestDatabases databases) : TestApp(databases)
{
    internal Func<Task>? OnTheWay { get; set; }

    protected override void Extend(IWebHostBuilder host) => host.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new Before(context =>
    {
        if (OnTheWay is { } happens)
        {
            (OnTheWay, context.Request.Body) = (null, new SlowBody(context.Request.Body, happens));
        }
    })));

    private sealed class SlowBody(Stream body, Func<Task> happens) : Stream
    {
        private bool _happened;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_happened)
            {
                _happened = true;
                await happens();
            }

            return await body.ReadAsync(buffer, cancellationToken);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
    }
}

/// <summary>A form is sent later than it was opened. Until then somebody else may sit there, or nobody.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class FormTests(SlowApp app) : IClassFixture<SlowApp>
{
    [DbFact]
    public async Task A_page_left_open_does_not_change_the_account_of_whoever_signed_in_since()
    {
        using var browser = await app.BrowserAsync(await app.AddPersonAsync("Ada"));
        var old = await browser.TokenAsync("/account");
        var carl = await app.AddPersonAsync("Carl");
        using var other = await app.BrowserAsync(carl);
        browser.SetCookie(SessionCookie.Name, other.Cookie(SessionCookie.Name)!);

        Assert.Equal("/account", (await browser.PostAsync("/account", old, ("Name", "Ada Beispiel"), ("Language", "de"))).Location);
        var page = await browser.GetAsync("/account");
        Assert.Contains("data-toast=\"Du bist jetzt als Carl angemeldet.\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("value=\"Carl\"", page.Html, StringComparison.Ordinal);
        Assert.Equal("Carl", await NameAsync(carl.Id));
    }

    [DbFact]
    public async Task An_old_page_works_on_after_the_same_person_signed_in_again()
    {
        var person = await app.AddPersonAsync("Berta");
        using var browser = await app.BrowserAsync(person);
        var old = await browser.TokenAsync("/account");
        await browser.PressAsync("/", "Abmelden");
        await browser.FillAsync("/login", ("Email", person.Email), ("Password", TestApp.Password));
        await browser.PostAsync("/account", old, ("Name", "Berta Beispiel"), ("Language", "de"));
        Assert.Equal("Berta Beispiel", await NameAsync(person.Id));
    }

    [DbFact]
    public async Task An_old_sign_in_page_does_not_swap_the_person()
    {
        var (first, second) = (await app.AddPersonAsync("First"), await app.AddPersonAsync("Second"));
        using var browser = app.Browser();
        var old = await browser.TokenAsync("/login");
        await browser.FillAsync("/login", ("Email", first.Email), ("Password", TestApp.Password));
        Assert.Equal("/login", (await browser.PostAsync("/login", old, ("Email", second.Email), ("Password", TestApp.Password))).Location);
        Assert.Equal("/", (await browser.GetAsync("/login")).Location);
        Assert.Contains("First@example.com", (await browser.GetAsync("/account")).Text, StringComparison.Ordinal);
    }

    [DbFact]
    public async Task Whoever_is_signed_out_while_the_form_is_on_its_way_changes_nothing()
    {
        var person = await app.AddPersonAsync("Late");
        using var browser = await app.BrowserAsync(person);
        var token = await browser.TokenAsync("/account");
        var happened = false;
        app.OnTheWay = async () =>
        {
            await app.WithDbAsync(db => db.Sessions.Where(x => x.AccountId == person.Id).ExecuteDeleteAsync());
            happened = true;
        };
        Assert.Equal("/login", (await browser.PostAsync("/account", token, ("Name", "Too late"), ("Language", "de"))).Location);
        Assert.True(happened);
        Assert.Equal("Late", await NameAsync(person.Id));
    }

    private Task<string> NameAsync(long id) => app.WithDbAsync(db => db.Accounts.Where(x => x.Id == id).Select(x => x.Name).SingleAsync());
}
