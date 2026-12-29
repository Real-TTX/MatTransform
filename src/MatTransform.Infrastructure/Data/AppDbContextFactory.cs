using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MatTransform.Infrastructure.Data;

/// <summary>
/// Lets <c>dotnet ef migrations</c> build the context without starting the app. Adding a migration needs no database; for commands that do, <c>MATTRANSFORM_DESIGN_CONNECTION</c>
/// names one.
/// </summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("MATTRANSFORM_DESIGN_CONNECTION") ?? "Host=localhost;Database=mattransform")
        .Options);
}
