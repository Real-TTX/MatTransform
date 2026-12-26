using MatTransform.Core.Accounts;
using MatTransform.Core.Deliveries;
using MatTransform.Infrastructure.Deliveries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Support;

/// <summary>Files on their way through the app, without a browser.</summary>
internal static class Deliver
{
    public static Task<Arrival> SendAsync(this TestApp app, Person actor, params (string Name, byte[] Content)[] files) =>
        app.DeliveriesAsync(service => service.AddAsync(actor, [.. files.Select(file => new SentFile(file.Name, file.Content.Length, () => new MemoryStream(file.Content)))]));

    /// <summary>Takes a file in and reads it.</summary>
    public static async Task<Delivery> ReadAsync(this TestApp app, Person actor, string name, byte[] content)
    {
        var id = Assert.Single((await app.SendAsync(actor, (name, content))).Added);
        await app.WorkAsync("files");
        return await app.DeliveryAsync(id);
    }

    public static Task<Delivery> DeliveryAsync(this TestApp app, long id) => app.WithDbAsync(db => db.Deliveries.AsNoTracking().SingleAsync(x => x.Id == id));

    public static Task<T> DeliveriesAsync<T>(this TestApp app, Func<DeliveryService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<DeliveryService>()));

    public static Task DeliveriesAsync(this TestApp app, Func<DeliveryService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<DeliveryService>()));
}
