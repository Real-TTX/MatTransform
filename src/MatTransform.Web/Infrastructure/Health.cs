using MatTransform.Infrastructure.Data;

namespace MatTransform.Web.Infrastructure;

/// <summary>Whether the app works, for Docker and for whoever watches it.</summary>
internal static class Health
{
    public const string Path = "/api/health";

    public static async Task<IResult> AnswerAsync(DatabaseStarter database, CancellationToken cancel) => await database.IsAnsweringAsync(cancel)
        ? Results.Json(new { status = "ok", version = AppVersion.Current })
        : Results.Json(new { status = "no database", version = AppVersion.Current }, statusCode: StatusCodes.Status503ServiceUnavailable);

    /// <summary>The check inside of the container (<c>--healthcheck</c>): the image has no curl.</summary>
    public static async Task<int> CheckAsync()
    {
        var port = (Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "7130").Split(';')[0];
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var answer = await client.GetAsync(new Uri($"http://127.0.0.1:{port}{Path}"));
            return answer.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }
}
