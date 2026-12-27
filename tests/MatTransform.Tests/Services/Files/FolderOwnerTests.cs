using MatTransform.Core.Settings;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Files;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Files;

/// <summary>With another database the app would take all files for left over ones.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class FolderOwnerTests(TestApp app) : IClassFixture<TestApp>
{
    private string Mark => Path.Combine(app.DataFolder, FolderOwner.Mark);

    [DbFact]
    public async Task Files_never_go_with_another_database()
    {
        var number = await NumberAsync(); // the app has started already
        Assert.Equal(number.ToString(), await File.ReadAllTextAsync(Mark));
        await ClaimAsync();

        foreach (var other in new Guid?[] { Guid.NewGuid(), null }) // another one, and a new one
        {
            await ChangeAsync(other);
            var error = await Assert.ThrowsAsync<DatabaseStartException>(ClaimAsync);
            Assert.Contains("belong to another database", error.Message, StringComparison.Ordinal);
            Assert.Equal((other, number.ToString()), (await NumberAsync(), await File.ReadAllTextAsync(Mark)));
        }

        await ChangeAsync(number);
        await ClaimAsync();
    }

    [DbFact]
    public async Task An_empty_folder_takes_the_number_of_the_database()
    {
        var number = await NumberAsync();
        File.Delete(Mark);
        await ClaimAsync();
        Assert.Equal((number, number.ToString()), (await NumberAsync(), await File.ReadAllTextAsync(Mark)));
    }

    private Task ClaimAsync() => app.WithAsync(sp => sp.GetRequiredService<FolderOwner>().ClaimAsync());

    private Task<Guid?> NumberAsync() => app.WithDbAsync(db => db.Settings.Where(x => x.Id == Setting.Only).Select(x => x.Installation).SingleAsync());

    private Task ChangeAsync(Guid? number) => app.WithDbAsync(db => db.Settings.ExecuteUpdateAsync(set => set.SetProperty(x => x.Installation, number)));
}
