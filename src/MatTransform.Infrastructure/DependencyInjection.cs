using MatTransform.Core;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatTransform.Infrastructure;

public static class DependencyInjection
{
    /// <summary>The business layer.</summary>
    public static IServiceCollection AddMatTransform(this IServiceCollection services, string connectionString)
    {
        TextCatalog.Add(typeof(DependencyInjection).Assembly);
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<CurrentAccount>();
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) => options.UseNpgsql(connectionString).AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
        services.AddScoped<DatabaseStarter>();
        services.AddScoped<PasswordGate>();
        services.AddScoped<SessionService>();
        services.AddScoped<SignInService>();
        services.AddScoped<AccountService>();
        services.AddScoped<SettingService>();
        return services;
    }
}
