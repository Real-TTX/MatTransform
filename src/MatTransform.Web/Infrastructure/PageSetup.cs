using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.WebEncoders;

namespace MatTransform.Web.Infrastructure;

internal static class PageSetup
{
    /// <summary>What the pages need: their helpers, the cookies, the limits.</summary>
    public static void AddPages(this IServiceCollection services, IConfiguration configuration)
    {
        // The keys that protect the forms. They lie in the data folder and belong into its backup.
        var keys = Path.GetFullPath(Path.Combine(configuration["DataDirectory"] ?? "data", "keys"));
        services.AddDataProtection().PersistKeysToFileSystem(Directory.CreateDirectory(keys)).SetApplicationName("MatTransform");

        services.AddSingleton<SessionCookie>();
        services.AddSingleton<PageTexts>();
        services.AddSingleton<Assets>();
        services.AddScoped<Visitor>();
        services.AddScoped<AccessFilter>();
        services.Configure<ForwardedHeadersOptions>(options => TrustedProxies.Configure(options, configuration[TrustedProxies.Variable]));
        services.Configure<WebEncoderOptions>(options => options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
        services.Configure<FormOptions>(options => options.ValueCountLimit = Limits.FormValues);
        services.Configure<CookieTempDataProviderOptions>(options =>
        {
            options.Cookie.Name = "mattransform.note";
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // a home network without HTTPS works too
        });
        services.AddSingleton<IAntiforgeryAdditionalDataProvider, FormOwner>();
        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "mattransform.form";
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.HeaderName = "RequestVerificationToken";
            options.SuppressXFrameOptionsHeader = true; // SecurityHeaders sets it for every answer
        });
        services.AddRazorPages().AddMvcOptions(options =>
        {
            options.Filters.AddService<AccessFilter>(int.MinValue); // before everything else, also before the check of the form
            options.Filters.Add<FormOwnerFilter>();
            options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
            options.MaxModelBindingCollectionSize = Limits.FormList;
        });

        // Styles and scripts travel compressed. The pages do not: over HTTPS their size would help somebody who guesses at a secret in them.
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.MimeTypes = ["text/css", "text/javascript", "image/svg+xml"];
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(RateLimits.SignIn, RateLimits.PerAddress(Limits.SignInsAMinute));
            options.AddPolicy(RateLimits.Upload, RateLimits.PerAccount(Limits.UploadsAMinute));
            options.AddPolicy(RateLimits.Mail, RateLimits.PerAddress(Limits.MailsAMinute));
        });
    }
}
