using System.Globalization;
using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Accounts;
using Microsoft.Extensions.Configuration;

namespace MatTransform.Infrastructure.Settings;

/// <summary>A variable of the installation cannot be right. The message names it and not its value, which may be a password in the wrong place.</summary>
public sealed class FixedSettingException(string variable, string expected) : Exception($"{variable} is wrong: {expected}.");

/// <summary>What the variables of the installation fix. What is set here counts, and the pages show it without a way to change it.</summary>
/// <param name="PublicUrl">The address for links in mails.</param>
/// <param name="MailFolder">For development: every mail becomes a file in this folder, and nothing is sent.</param>
/// <param name="DataFolder">Where the app keeps its files.</param>
/// <param name="TimeZone">The clock of the pages, and what a time with a zone of its own in a file is turned into.</param>
public sealed record FixedSettings(string? PublicUrl, MailServer? Mail, string? MailFolder, string DataFolder, string TimeZone = "Europe/Berlin")
{
    /// <summary>The port of the mail relay of the Mat apps.</summary>
    private const int RelayPort = 2025;

    /// <summary>What a clock on the wall shows at this moment.</summary>
    public DateTime Now(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return Local(clock.GetUtcNow().UtcDateTime);
    }

    /// <summary>The same for another moment.</summary>
    public DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(TimeZone));

    /// <summary>The way back. In spring an hour is missing on the clock; whoever names it means the one after it.</summary>
    public DateTime Utc(DateTime local)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(zone.IsInvalidTime(local) ? local.AddHours(1) : local, DateTimeKind.Unspecified), zone);
    }

    /// <exception cref="FixedSettingException">The program must not start with it.</exception>
    public static FixedSettings Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var folder = Text(configuration["Mail:Folder"]);
        return new FixedSettings(ReadUrl(Text(configuration["MAT_PUBLIC_URL"])), ReadMail(configuration, folder), folder, Path.GetFullPath(configuration["DataDirectory"] ?? "data"), Text(configuration["TimeZone"]) ?? "Europe/Berlin");
    }

    private static string? ReadUrl(string? text) =>
        text is null ? null : PublicAddress.TryRead(text, out var url) ? url : throw new FixedSettingException("MAT_PUBLIC_URL", "an address like https://prices.example.com");

    private static MailServer? ReadMail(IConfiguration configuration, string? folder)
    {
        var from = Text(configuration["MATSMTP_FROM"]);
        if (folder is not null)
        {
            return new MailServer(folder, 0, null, null, from ?? "mattransform@example.com", MailSecurity.None);
        }

        if (Text(configuration["MATSMTP_HOST"]) is not { } host)
        {
            return null;
        }

        var port = Text(configuration["MATSMTP_PORT"]) is not { } number ? RelayPort
            : int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var read) && read is > 0 and < 65536 ? read : throw new FixedSettingException("MATSMTP_PORT", "a number from 1 to 65535");
        var security = Text(configuration["MATSMTP_TLS"])?.ToLowerInvariant() switch
        {
            null => MailSecurity.Auto,
            "none" => MailSecurity.None,
            "starttls" => MailSecurity.StartTls,
            "tls" => MailSecurity.Tls,
            _ => throw new FixedSettingException("MATSMTP_TLS", "none, starttls or tls"),
        };
        var sender = EmailAddress.TryRead(from, out var address) ? address : throw new FixedSettingException("MATSMTP_FROM", "an address like prices@example.com");
        return new MailServer(host, port, Text(configuration["MATSMTP_USERNAME"]), configuration["MATSMTP_PASSWORD"]?.TrimEnd('\r', '\n'), sender, security);
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
