using System.Globalization;
using System.Text;
using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Core.Rights;
using MatTransform.Engine.Writing;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Support;

/// <summary>Lists of a supplier who is known already. Each supplier has columns of its own, so nobody is taken for somebody else.</summary>
/// <param name="Person">Who has put the first one out.</param>
/// <param name="First">The delivery of the first list, in January.</param>
/// <param name="Tag">What is in the names of the columns.</param>
internal sealed record Known(TestApp App, Person Person, long Profile, long First, string Name, string Tag, string Target)
{
    /// <summary>A supplier whose first list has gone out: 40 articles.</summary>
    /// <param name="list">Another first list.</param>
    public static async Task<Known> BeginAsync(TestApp app, AppRole role = AppRole.Editor, Func<string, string>? list = null, params OutputFormat[] formats)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var person = await app.AddPersonAsync("Knows" + tag, role);
        var target = await app.TargetAsync(formats.Length == 0 ? [new CsvFormat()] : formats);
        var saved = await app.PutOutAsync(person, target, "Falkner " + tag, (list ?? (own => List(own)))(tag));
        Assert.Equal(DeliveryState.Done, (await app.DeliveryAsync(saved.Delivery!.Value)).State);
        return new Known(app, person, saved.Profile, saved.Delivery.Value, "Falkner " + tag, tag, target);
    }

    /// <summary>What the article with this number costs, as it stands in a German list.</summary>
    public static string Price(int number, decimal times = 1) => ((50 + number) * 1.1m * times).ToString("0.00", CultureInfo.GetCultureInfo("de"));

    /// <param name="price">The price of an article by its number; nothing for the one that <see cref="Price"/> says.</param>
    public static string List(string tag, int articles = 40, int from = 1, Func<int, string>? price = null, string heading = "price", Func<int, string>? sku = null, Func<int, string>? name = null)
    {
        var text = new StringBuilder($"sku;name;gtin;{heading};{tag}a;{tag}b;{tag}c;{tag}d\n");
        for (var i = from; i < from + articles; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"{sku?.Invoke(i) ?? $"F-{10000 + i}"};{name?.Invoke(i) ?? $"Artikel {i}"};;{price?.Invoke(i) ?? Price(i)};{i};x;y;z\n");
        }

        return text.ToString();
    }

    /// <summary>Sends another list and does everything that MatTransform does without a person.</summary>
    public async Task<Delivery> SendAsync(string? list = null, string name = "liste.csv", Person? by = null) => await App.ReadAsync(by ?? Person, name, Encoding.UTF8.GetBytes(list ?? List(Tag)));

    /// <summary>The reasons in English, as the page shows them.</summary>
    public async Task<string> ReasonsAsync(long delivery) => string.Join(" | ", (await RunAsync(delivery)).Reasons.Select(reason => reason.Text("en")));

    public Task<DeliveryRun> RunAsync(long delivery) => App.WithDbAsync(db => db.Runs.AsNoTracking().SingleAsync(run => db.Deliveries.Any(x => x.Id == delivery && x.RunId == run.Id)));

    /// <summary>What a list became that nobody has looked at.</summary>
    public async Task<(DeliveryState State, string Reasons)> OutcomeAsync(string list, string name = "liste.csv")
    {
        var delivery = await SendAsync(list, name);
        return (delivery.State, delivery.RunId is null ? "" : await ReasonsAsync(delivery.Id));
    }

    public Task AnswerAsync(long delivery, params TypedAnswer[] answers) => AnswerAsync(Person, delivery, answers);

    public Task AnswerAsync(Person actor, long delivery, params TypedAnswer[] answers) => App.WithAsync(async sp =>
    {
        var service = sp.GetRequiredService<QuestionService>();
        var question = await service.GetAsync(actor, delivery) ?? throw new InvalidOperationException("Nothing is asked.");
        await service.AnswerAsync(actor, delivery, question.Version, answers);
    });

    /// <summary>Puts out what the page shows.</summary>
    public async Task PutOutAsync(long delivery)
    {
        var run = await RunAsync(delivery);
        await App.OrdersAsync(orders => orders.PutOutAsync(Person, delivery, run.Id, [.. run.Input.Outputs.Select(output => output.Key)]));
        await App.WorkAsync("files");
    }

    public async Task<string> TextAsync(long delivery)
    {
        var file = (await App.ResultAsync(Person, delivery)).Files[0];
        return Encoding.UTF8.GetString(await App.DownloadAsync(Person, delivery, file)).TrimStart('﻿');
    }

    public Task<T> ProfilesAsync<T>(Func<ProfileService, Task<T>> work) => App.WithAsync(sp => work(sp.GetRequiredService<ProfileService>()));

    public Task<T> VersionsAsync<T>(Func<VersionService, Task<T>> work) => App.WithAsync(sp => work(sp.GetRequiredService<VersionService>()));

    public Task<int> VersionAsync() => App.WithDbAsync(db => db.Versions.Where(x => x.ProfileId == Profile).MaxAsync(x => x.Number));

    /// <summary>Changes the profile and saves it, without a list that goes out.</summary>
    public async Task ChangeAsync(Func<MatTransform.Core.Documents.ProfileContent, MatTransform.Core.Documents.ProfileContent> change)
    {
        var draft = (await App.OpenAsync(Person, First)).Id;
        await App.ChangeAsync(Person, draft, change);
        await App.SaveAsync(Person, draft, putOut: false);
        await App.WorkAsync("files");
    }
}
