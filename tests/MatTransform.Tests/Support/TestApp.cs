using System.Net;
using MatTransform.Core.Accounts;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Support;

/// <summary>The whole app on a database of its own, one for each test class.</summary>
public class TestApp(TestDatabases databases) : IAsyncLifetime
{
    public const string Password = "Start12345";

    private static readonly Lazy<string> PasswordHash = new(() => Passwords.Hash(Password));
    private readonly string _data = Path.Combine(Path.GetTempPath(), "mattransform-tests", Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program>? _factory;
    private string? _connection;

    internal MovedClock Clock { get; } = new();

    /// <summary>What an app for special tests has on top.</summary>
    protected virtual void Extend(IWebHostBuilder host)
    {
    }

    public async Task InitializeAsync()
    {
        if (TestDatabases.Missing is not null)
        {
            return;
        }

        _connection = await databases.CreateAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:Default", _connection).UseSetting("DataDirectory", _data);
            host.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
            Extend(host);
        });
        _ = _factory.Services; // starts it
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
            Directory.Delete(_data, true);
        }

        if (_connection is not null)
        {
            await TestDatabases.DropAsync(_connection);
        }
    }

    /// <summary>Takes the database away while the app is running.</summary>
    internal Task LoseDatabaseAsync() => TestDatabases.DropAsync(_connection!);

    /// <summary>Runs something with the services of one request.</summary>
    internal async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = _factory!.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    internal Task WithAsync(Func<IServiceProvider, Task> work) => WithAsync(async sp =>
    {
        await work(sp);
        return 0;
    });

    internal Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work) => WithAsync(sp => work(sp.GetRequiredService<AppDbContext>()));

    /// <summary>A person written straight into the database, with <see cref="Password"/>.</summary>
    internal Task<Person> AddPersonAsync(string name, AppRole role = AppRole.Viewer) => WithDbAsync(async db =>
    {
        var email = name + "@example.com";
        var account = new Account { Name = name, Email = email, EmailKey = EmailAddress.Normalize(email), Language = Languages.German, Role = role, PasswordHash = PasswordHash.Value };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return new Person(account.Id, account.Name, account.Email, account.Language, account.Theme, account.Role);
    });

    /// <summary>A browser in which nobody is signed in.</summary>
    internal Browser Browser()
    {
        var cookies = new CookieContainer();
        return new Browser(_factory!.CreateDefaultClient(Support.Browser.Home, new CookieContainerHandler(cookies)), cookies);
    }

    /// <summary>A browser in which this person is signed in already.</summary>
    internal async Task<Browser> BrowserAsync(Person person, string userAgent = "test")
    {
        var browser = Browser();
        browser.SetCookie(SessionCookie.Name, await WithAsync(sp => sp.GetRequiredService<SignInService>().SignInAsync(person.Email, Password, false, new ClientInfo(null, userAgent))) ?? throw new InvalidOperationException("The sign-in failed."));
        return browser;
    }
}
