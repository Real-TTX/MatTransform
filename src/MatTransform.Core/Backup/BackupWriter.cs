using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MatTransform.Core.Documents;

namespace MatTransform.Core.Backup;

/// <summary>Writes a backup piece by piece, so that no more than one profile lies in memory. The last thing in it is the fingerprint of everything before.</summary>
public sealed class BackupWriter : IDisposable
{
    internal const string App = "MatTransform";

    /// <summary>The number of the way in which it is written. A program refuses a higher one than its own.</summary>
    internal const int Format = 1;

    private readonly Stream _file;
    private readonly ArrayBufferWriter<byte> _piece = new();
    private readonly Utf8JsonWriter _json;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    /// <param name="file">Stays open.</param>
    /// <param name="head">Everything apart from the profiles.</param>
    public BackupWriter(Stream file, BackupContent head)
    {
        ArgumentNullException.ThrowIfNull(head);
        _file = file;
        _json = new Utf8JsonWriter(_piece, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        _json.WriteStartObject();
        _json.WriteString("app", App); // these three come first: by them the reader sees what it has before it
        _json.WriteNumber("format", Format);
        Write("kind", head.Kind);
        Write("created", head.Created);
        Write("targets", head.Targets);
        Write("rules", head.Rules);
        if (head.Settings is { } settings)
        {
            Write("settings", settings);
        }

        _json.WriteStartArray("profiles");
        foreach (var profile in head.Profiles)
        {
            Add(profile);
        }
    }

    /// <summary>How large the file is so far.</summary>
    public long Length { get; private set; }

    /// <summary>What stands behind everything else.</summary>
    internal static byte[] End(ReadOnlySpan<byte> hash) => Encoding.ASCII.GetBytes($",\"sha256\":\"{Convert.ToHexStringLower(hash)}\"}}");

    public void Add(BackupProfile profile)
    {
        JsonSerializer.Serialize(_json, profile, EngineJson.Options);
        Send();
    }

    public void Finish()
    {
        _json.WriteEndArray();
        Send();
        _file.Write(End(_hash.GetHashAndReset()));
    }

    public void Dispose()
    {
        _json.Dispose();
        _hash.Dispose();
    }

    private void Write<T>(string name, T part)
    {
        _json.WritePropertyName(name);
        JsonSerializer.Serialize(_json, part, EngineJson.Options);
    }

    private void Send()
    {
        _json.Flush();
        _hash.AppendData(_piece.WrittenSpan);
        _file.Write(_piece.WrittenSpan);
        Length += _piece.WrittenCount;
        _piece.ResetWrittenCount();
    }
}
