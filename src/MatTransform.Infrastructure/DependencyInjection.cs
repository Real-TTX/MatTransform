using MatTransform.Core;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Infrastructure.Backup;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using MatTransform.Infrastructure.Housekeeping;
using MatTransform.Infrastructure.Jobs;
using MatTransform.Infrastructure.Log;
using MatTransform.Infrastructure.Mail;
using MatTransform.Infrastructure.People;
using MatTransform.Infrastructure.Profiles;
using MatTransform.Infrastructure.Rules;
using MatTransform.Infrastructure.Settings;
using MatTransform.Infrastructure.Targets;
using MatTransform.Infrastructure.Workbench;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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
        services.AddSingleton(sp => FixedSettings.Read(sp.GetRequiredService<IConfiguration>()));
        services.AddSingleton<Vault>();
        services.AddScoped<DatabaseStarter>();
        services.AddScoped<FolderOwner>();
        services.AddScoped<LogWriter>();
        services.AddScoped<LogService>();
        services.AddScoped<SettingService>();
        services.AddScoped<TargetService>();
        services.AddScoped<OutputService>();
        services.AddScoped<RuleService>();
        services.AddScoped<RuleTrialService>();
        services.AddScoped<SampleMaker>();
        services.AddDeliveries();
        services.AddWorkbench();
        services.AddBackup();
        services.AddAccounts();
        services.AddMail();
        services.AddJobs();
        return services;
    }

    private static void AddAccounts(this IServiceCollection services)
    {
        services.AddScoped<PasswordGate>();
        services.AddScoped<SessionService>();
        services.AddScoped<SignInService>();
        services.AddScoped<AccountService>();
        services.AddScoped<TwoFactorService>();
        services.AddScoped<ResetService>();
        services.AddScoped<PeopleService>();
        services.AddScoped<InvitationService>();
    }

    private static void AddMail(this IServiceCollection services)
    {
        services.AddSingleton<IMailTransport>(sp => sp.GetRequiredService<FixedSettings>().MailFolder is null ? new SmtpTransport() : new FolderTransport());
        services.AddScoped<MailConnection>();
        services.AddScoped<MailQueue>();
        services.AddScoped<IJobHandler, MailHandler>();
    }

    private static void AddDeliveries(this IServiceCollection services)
    {
        services.AddSingleton<FileStore>();
        services.AddSingleton<RunGate>();
        services.AddSingleton<OpenFiles>();
        services.AddScoped<DeliveryService>();
        services.AddScoped<ProfileStart>();
        services.AddScoped<DeliveryKeeper>();
        services.AddSingleton<RunProgress>();
        services.AddScoped<RunInputs>();
        services.AddScoped<Calculation>();
        services.AddScoped<VersionWriter>();
        services.AddScoped<VersionService>();
        services.AddScoped<ProfileService>();
        services.AddScoped<ProfileRemover>();
        services.AddScoped<QuestionService>();
        services.AddScoped<Learning>();
        services.AddScoped<Unlearning>();
        services.AddScoped<ListOrder>();
        services.AddScoped<Recognition>();
        services.AddScoped<OrderService>();
        services.AddScoped<OtherProfile>();
        services.AddScoped<ResultService>();
        services.AddScoped<IJobHandler, ReadHandler>();
        services.AddScoped<IJobHandler, RunHandler>();
    }

    private static void AddWorkbench(this IServiceCollection services)
    {
        services.AddSingleton<Counter>();
        services.AddSingleton<BenchMemory>();
        services.AddSingleton<ChangeMemory>();
        services.AddScoped<DraftStore>();
        services.AddScoped<DraftOpener>();
        services.AddScoped<ProfileSaver>();
        services.AddScoped<WorkbenchService>();
    }

    private static void AddBackup(this IServiceCollection services)
    {
        services.AddSingleton<BackupStore>();
        services.AddScoped<InstallationReader>();
        services.AddScoped<BackupMaker>();
        services.AddScoped<BackupService>();
        services.AddScoped<RestoreWriter>();
        services.AddScoped<RestoreService>();
        services.AddScoped<BackupHandler>();
        services.AddScoped<IJobHandler>(sp => sp.GetRequiredService<BackupHandler>());
        services.AddScoped<DeliveryClearer>();
    }

    private static void AddJobs(this IServiceCollection services)
    {
        services.AddSingleton<JobSignal>();
        services.AddSingleton<JobRunner>();
        services.AddScoped<JobQueue>();
        services.AddHostedService<JobWorker>();
        services.AddHostedService<Housekeeper>();
    }
}
