using MatTransform.Infrastructure;
using MatTransform.Web.Infrastructure;

if (args is ["--healthcheck"])
{
    return await Health.CheckAsync();
}

AppContext.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromSeconds(2)); // no text from outside holds an expression up for longer
TextCatalog.Add(typeof(Program).Assembly);
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = Limits.Request;
});
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning); // it writes every address down, and some carry the key to an account
builder.Services.AddMatTransform(builder.Configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("The setting ConnectionStrings__Default is missing."));
builder.Services.AddPages(builder.Configuration);

if (args is [PasswordLink.Argument, var email])
{
    builder.Logging.SetMinimumLevel(LogLevel.Warning); // nothing but the link is wanted
    await using var shell = builder.Build();
    return await PasswordLink.WriteAsync(shell.Services.GetRequiredService<IServiceScopeFactory>(), email, Console.Out);
}

var app = builder.Build();
if (!await Startup.PrepareAsync(app))
{
    await app.DisposeAsync(); // writes what is left of the log
    return 1;
}

app.UseForwardedHeaders();
app.UseExceptionHandler("/error");
app.UseStatusCodePagesWithReExecute("/error", "?code={0}");
app.UseMiddleware<SecurityHeaders>();
app.UseResponseCompression();
app.UseStaticFiles(new StaticFileOptions
{
    // a file with its version in the address (?v=) never changes; the others are asked for again
    OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = file.Context.Request.Query.ContainsKey("v") ? "public,max-age=31536000,immutable" : "no-cache",
});
app.UseRouting();
app.UseMiddleware<SessionMiddleware>();
app.UseMiddleware<LanguageMiddleware>();
app.UseRateLimiter();
app.UseMiddleware<TooLarge>();
app.MapGet(Health.Path, Health.AnswerAsync);
app.MapRazorPages();
await app.RunAsync();
return 0;

/// <summary>Named so that the tests can start the app.</summary>
public partial class Program;
