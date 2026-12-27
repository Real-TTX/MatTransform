using System.Net;
using MatTransform.Core.Accounts;
using MatTransform.Core.Log;
using MatTransform.Core.Mail;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Housekeeping;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.Settings;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MatTransform.Tests.Support;

/// <summary>The whole app on a database of its own, one for each test class.</summary>
public class TestApp(TestDatabases databases) : IAsyncLifetime
{
    public const string Password = "Start12345";

    /// <summary>Where the links in mails lead once <see cref="ConnectMailAsync"/> has run.</summary>
    public const string PublicUrl = "https://prices.example.com";

    private static readonly Lazy<string> PasswordHash = new(() => Passwords.Hash(Password));
    private readonly string _data = Path.Combine(Path.GetTempPath(), "mattransform-tests", Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program>? _factory;
    private string? _connection;

    internal MovedClock Clock { get; } = new();

    internal FakeMail Mail { get; } = new();

    /// <summary>What an app for special tests has on top.</summary>
    protected virtual void Extend(IWebHostBuilder host)
    {
    }

    /// <summary>What has to be there before the first test.</summary>
    protected virtual Task PrepareAsync() => Task.CompletedTask;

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
            host.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock).AddSingleton<IMailTransport>(Mail);
                foreach (var worker in services.Where(service => service.ServiceType == typeof(IHostedService) && HasOwnTime(service.ImplementationType)).ToList())
                {
                    services.Remove(worker); // the tests say when a job is done
                }
            });
            Extend(host);
        });
        _ = _factory.Services; // starts it
        await PrepareAsync();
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

    internal string DataFolder => _data;

    internal IServiceScopeFactory Scopes => _factory!.Services.GetRequiredService<IServiceScopeFactory>();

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

    /// <summary>The log, the oldest line first. Each of its lines can be read in every language.</summary>
    internal async Task<List<LogEntry>> LogAsync()
    {
        var lines = await WithDbAsync(db => db.Log.AsNoTracking().OrderBy(x => x.Id).ToListAsync());
        Assert.All(lines, line => Assert.All(Languages.All, language => Assert.DoesNotContain('{', LogSentence.Of(line.Action, line.Values, language))));
        return lines;
    }

    /// <summary>Does all jobs of a lane that may run now.</summary>
    internal Task WorkAsync(string lane = MailHandler.Name) => WithAsync(async sp =>
    {
        while (await sp.GetRequiredService<JobRunner>().RunNextAsync(lane, CancellationToken.None))
        {
        }
    });

    /// <summary>From now on mails go out, and links in them begin with <see cref="PublicUrl"/>.</summary>
    internal async Task ConnectMailAsync()
    {
        var actor = await AddPersonAsync("Post" + Guid.NewGuid().ToString("N")[..6], AppRole.Administrator);
        await WithAsync(sp => sp.GetRequiredService<SettingService>().SaveAddressAsync(actor, PublicUrl));
        await WithAsync(sp => sp.GetRequiredService<MailConnection>().SaveAsync(actor, new MailInput("smtp.example.com", 587, "post", "secret of the post", "prices@example.com")));
    }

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

    private static bool HasOwnTime(Type? worker) => worker == typeof(JobWorker) || worker == typeof(Housekeeper);
}
