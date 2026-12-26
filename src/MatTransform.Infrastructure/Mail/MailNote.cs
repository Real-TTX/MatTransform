using System.Text.Json;
using MatTransform.Core.Mail;
using MatTransform.Infrastructure.Settings;

namespace MatTransform.Infrastructure.Mail;

/// <summary>What a waiting mail keeps. It is stored encrypted, because the link in it opens an account.</summary>
/// <param name="Until">After that nobody can use the link any more, and the mail is dropped.</param>
/// <param name="Values">What goes into the places of its text.</param>
internal sealed record MailNote(MailKind Kind, string To, string Name, string Language, string? Link, DateTime? Until, IReadOnlyList<string> Values)
{
    public string Close(Vault vault) => vault.Close(JsonSerializer.Serialize(this), Vault.Mail);

    public static MailNote? Open(Vault vault, string? payload) => vault.Open(payload, Vault.Mail) is { } text ? JsonSerializer.Deserialize<MailNote>(text) : null;
}
