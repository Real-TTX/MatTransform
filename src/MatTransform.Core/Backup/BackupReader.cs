using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatTransform.Core.Documents;

namespace MatTransform.Core.Backup;

/// <summary>Reads a backup. Either all of it is right, or nothing of it is taken.</summary>
public static class BackupReader
{
    private static readonly JsonSerializerOptions Options = new(EngineJson.Options) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    /// <param name="now">In UTC. Nothing in a backup is from later than tomorrow.</param>
    /// <exception cref="RuleException">It is no backup, or it is damaged, too large or from a newer program. When only profiles are damaged it names them.</exception>
    public static BackupContent Read(Stream file, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length > Limits.Backup)
        {
            throw new RuleException("Rule.BackupTooLarge", "File", Limits.Backup / 1024 / 1024);
        }

        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        switch (FormatOf(bytes))
        {
            case null: throw new RuleException("Rule.BackupForeign", "File");
            case > BackupWriter.Format: throw new RuleException("Rule.BackupNewer", "File");
        }

        try
        {
            DemandWhole(bytes);
            DemandNoGaps(bytes);
            var written = JsonSerializer.Deserialize<Envelope>(bytes, Options)!;
            return BackupCheck.Demand(new BackupContent(written.Kind, written.Created, written.Targets, written.Rules, written.Profiles, written.Settings), now);
        }
        catch (Exception ex) when (IsDamage(ex) && ex is not RuleException { Key: "Rule.BackupProfile" })
        {
            throw new RuleException("Rule.BackupDamaged", "File");
        }
    }

    /// <summary>What comes of values that nobody could have set up here.</summary>
    internal static bool IsDamage(Exception error) => error is JsonException or RuleException or ArgumentException or FormatException or OverflowException or InvalidOperationException or NotSupportedException;

    /// <summary>Looks at the first two values only. A file that does not begin with them is something else.</summary>
    private static int? FormatOf(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var json = new Utf8JsonReader(bytes, isFinalBlock: false, default);
            return json.Read() && json.TokenType == JsonTokenType.StartObject && json.Read() && json.ValueTextEquals("app") && json.Read() && json.TokenType == JsonTokenType.String && json.ValueTextEquals(BackupWriter.App)
                && json.Read() && json.ValueTextEquals("format") && json.Read() && json.TryGetInt32(out var format) ? format : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>One digit in a price that has changed on the way would be read without a word, so the fingerprint has to fit.</summary>
    private static void DemandWhole(ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        var end = bytes.Length - BackupWriter.End(hash).Length;
        SHA256.HashData(bytes[..Math.Max(0, end)], hash);
        if (end < 0 || !bytes[end..].SequenceEqual(BackupWriter.End(hash)))
        {
            throw new JsonException();
        }
    }

    /// <summary>No list holds nothing in one of its places. The serializer would let that through.</summary>
    private static void DemandNoGaps(ReadOnlySpan<byte> bytes)
    {
        var json = new Utf8JsonReader(bytes);
        var isList = new Stack<bool>();
        while (json.Read())
        {
            switch (json.TokenType)
            {
                case JsonTokenType.StartArray or JsonTokenType.StartObject:
                    isList.Push(json.TokenType == JsonTokenType.StartArray);
                    break;
                case JsonTokenType.EndArray or JsonTokenType.EndObject:
                    isList.Pop();
                    break;
                case JsonTokenType.Null when isList.Peek():
                    throw new JsonException();
            }
        }
    }

    private sealed record Envelope(string App, int Format, BackupKind Kind, DateTime Created, IReadOnlyList<BackupTarget> Targets, IReadOnlyList<BackupRule> Rules, IReadOnlyList<BackupProfile> Profiles, string Sha256, BackupSettings? Settings = null);
}
