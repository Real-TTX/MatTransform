using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace MatTransform.Tests.Support;

/// <summary>What came back. <see cref="Location"/> is where the browser is sent, <see cref="File"/> the name under which it saves what comes.</summary>
internal sealed record Answer(HttpStatusCode Status, string? Location, string Html, HttpResponseHeaders Headers, string? File, string? Type)
{
    /// <summary>What somebody reads, without the tags.</summary>
    public string Text => Browser.Plain(Html);

    /// <summary>What the fields with this name hold.</summary>
    public IReadOnlyList<string> Values(string name) => [.. Browser.Fields(Html).Where(field => field.Name == name).Select(field => field.Value)];
}

/// <summary>Somebody at the app. Keeps cookies, follows no redirect by itself, and can only fill in what is on the page.</summary>
internal sealed partial class Browser(HttpClient http, CookieContainer cookies) : IDisposable
{
    private const string TokenName = "__RequestVerificationToken";

    public static Uri Home { get; } = new("http://localhost/");

    /// <summary>The name of the server that every request claims. Anybody can write there what he likes.</summary>
    public string? Host { get; set; }

    /// <summary>What a proxy in front says the browser speaks with it: "https".</summary>
    public string? Scheme { get; set; }

    /// <summary>What it sends with every form.</summary>
    public Dictionary<string, string> Headers { get; } = [];

    public string? Cookie(string name) => cookies.GetCookies(Home)[name]?.Value;

    public void SetCookie(string name, string value) => cookies.Add(Home, new Cookie(name, value));

    public async Task<Answer> GetAsync(string path, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        Claim(request);
        foreach (var (name, value) in headers)
        {
            request.Headers.Add(name, value);
        }

        using var response = await http.SendAsync(request);
        return await ReadAsync(response);
    }

    /// <summary>Sends exactly these fields.</summary>
    public Task<Answer> PostAsync(string path, params (string Name, string Value)[] fields) => PostFromAsync(null, path, fields);

    /// <summary>Sends them through a proxy that says from which address they come.</summary>
    public async Task<Answer> PostFromAsync(string? address, string path, params (string Name, string Value)[] fields)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = new FormUrlEncodedContent(fields.Select(field => KeyValuePair.Create(field.Name, field.Value))) };
        Claim(request);
        if (address is not null)
        {
            request.Headers.Add("X-Forwarded-For", address);
        }

        foreach (var (name, value) in Headers)
        {
            request.Headers.Add(name, value);
        }

        using var response = await http.SendAsync(request);
        return await ReadAsync(response);
    }

    /// <summary>Opens the page, fills in the form that has all these fields and sends it.</summary>
    public async Task<Answer> FillAsync(string path, params (string Name, string Value)[] fields)
    {
        var form = Forms(await OpenAsync(path)).FirstOrDefault(form => fields.All(field => Fields(form).Any(there => there.Name == field.Name)))
            ?? throw new InvalidOperationException($"{path} has no form with {string.Join(", ", fields.Select(field => field.Name))}.");
        return await SendAsync(form, fields);
    }

    /// <summary>Fills in the first form of the content on a page that is open already, and sends it.</summary>
    public Task<Answer> SendAsync(Answer page, params (string Name, string Value)[] fields) => SendAsync(MainForm(page), fields);

    /// <summary>Sends that form with another of its buttons, one that leads to this address.</summary>
    public Task<Answer> SendToAsync(string path, Answer page, params (string Name, string Value)[] fields) => PostAsync(path, With(fields, MainForm(page)));

    /// <summary>Sends the form on an open page that leads to this address.</summary>
    public Task<Answer> SubmitAsync(string path, Answer page) => PostAsync(path, With([], Forms(page).First(form => ActionOf(form) == path)));

    /// <summary>Opens the page and sends files with the form on it that takes some.</summary>
    public Task<Answer> UploadAsync(string path, params (string Name, byte[] Content)[] files) => UploadToAsync(path, "files", files);

    /// <param name="field">What the field is called that takes them.</param>
    public async Task<Answer> UploadToAsync(string path, string field, params (string Name, byte[] Content)[] files)
    {
        var form = Forms(await OpenAsync(path)).First(form => form.Contains("type=\"file\"", StringComparison.Ordinal));
        using var content = new MultipartFormDataContent();
        foreach (var (name, value) in Fields(form).Where(there => there.Name != field))
        {
            content.Add(new StringContent(value), name);
        }

        foreach (var (name, bytes) in files)
        {
            content.Add(new ByteArrayContent(bytes), field, name);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(ActionOf(form), UriKind.Relative)) { Content = content };
        using var response = await http.SendAsync(request);
        return await ReadAsync(response);
    }

    /// <summary>Opens the page and presses the first button with these words.</summary>
    public async Task<Answer> PressAsync(string path, string words)
    {
        var form = Forms(await OpenAsync(path)).FirstOrDefault(form => Buttons().Matches(form).Any(button => Plain(button.Value) == words))
            ?? throw new InvalidOperationException($"{path} has no button \"{words}\" in a form.");
        return await SendAsync(form);
    }

    /// <summary>What protects the forms of this page. With it somebody can send what no form on it offers.</summary>
    public async Task<(string Name, string Value)> TokenAsync(string path) => (TokenName, Forms(await OpenAsync(path)).SelectMany(Fields).First(field => field.Name == TokenName).Value);

    public static string Plain(string html) => Blanks().Replace(WebUtility.HtmlDecode(Tags().Replace(html, " ")), " ").Trim();

    public void Dispose() => http.Dispose();

    private async Task<Answer> OpenAsync(string path)
    {
        var page = await GetAsync(path);
        return page.Status == HttpStatusCode.OK ? page : throw new InvalidOperationException($"{path} answers {page.Status} {page.Location}.");
    }

    private Task<Answer> SendAsync(string form, params (string Name, string Value)[] fields) => PostAsync(ActionOf(form), With(fields, form));

    private static string ActionOf(string form) => Attributes(form[..(form.IndexOf('>', StringComparison.Ordinal) + 1)])["action"];

    /// <summary>The fields of the form, some of them filled in anew.</summary>
    private static (string Name, string Value)[] With((string Name, string Value)[] fields, string form) => [.. fields, .. Fields(form).Where(there => fields.All(field => field.Name != there.Name))];

    private void Claim(HttpRequestMessage request)
    {
        request.Headers.Host = Host;
        if (Scheme is not null)
        {
            request.Headers.Add("X-Forwarded-Proto", Scheme);
        }
    }

    private static string MainForm(Answer page) => Form().Match(page.Html, page.Html.IndexOf("<main", StringComparison.Ordinal)).Value;

    private static IEnumerable<string> Forms(Answer page) => Form().Matches(page.Html).Select(match => match.Value);

    /// <summary>The fields with what they hold: also the hidden ones, and no box that is not ticked.</summary>
    public static IEnumerable<(string Name, string Value)> Fields(string form) => [.. Lines(form), .. Areas().Matches(form).Select(area => (area.Groups[1].Value, FirstBreak().Replace(WebUtility.HtmlDecode(area.Groups[2].Value), "")))];

    private static IEnumerable<(string Name, string Value)> Lines(string form) => Inputs().Matches(form).Select(input => (Tag: input.Value, All: Attributes(input.Value)))
        .Where(input => input.All.ContainsKey("name") && (input.All.GetValueOrDefault("type") is not ("checkbox" or "radio") || input.Tag.Contains(" checked", StringComparison.Ordinal)))
        .Select(input => (input.All["name"], input.All.GetValueOrDefault("value", "")));

    private static Dictionary<string, string> Attributes(string tag) => AttributePairs().Matches(tag).DistinctBy(match => match.Groups[1].Value)
        .ToDictionary(match => match.Groups[1].Value, match => WebUtility.HtmlDecode(match.Groups[2].Value), StringComparer.Ordinal);

    private static async Task<Answer> ReadAsync(HttpResponseMessage response) =>
        new(response.StatusCode, response.Headers.Location?.OriginalString, await response.Content.ReadAsStringAsync(), response.Headers, Disposition(response)?.FileNameStar ?? Disposition(response)?.FileName?.Trim('"'), response.Content.Headers.ContentType?.MediaType);

    private static ContentDispositionHeaderValue? Disposition(HttpResponseMessage response) => response.Content.Headers.ContentDisposition;

    [GeneratedRegex("<form[ >].*?</form>", RegexOptions.Singleline)]
    private static partial Regex Form();

    [GeneratedRegex("<button[ >].*?</button>", RegexOptions.Singleline)]
    private static partial Regex Buttons();

    /// <summary>The first line break of a field with several lines does not count.</summary>
    [GeneratedRegex("\\A\\r?\\n")]
    private static partial Regex FirstBreak();

    [GeneratedRegex("<textarea[^>]* name=\"([^\"]+)\"[^>]*>(.*?)</textarea>", RegexOptions.Singleline)]
    private static partial Regex Areas();

    [GeneratedRegex("<input[^>]*>")]
    private static partial Regex Inputs();

    [GeneratedRegex("\\s([a-zA-Z-]+)=\"([^\"]*)\"")]
    private static partial Regex AttributePairs();

    [GeneratedRegex("<(script|svg)[ >].*?</\\1>|<[^>]+>", RegexOptions.Singleline)]
    private static partial Regex Tags();

    [GeneratedRegex("\\s+")]
    private static partial Regex Blanks();
}
