using System.Buffers;
using System.Text;

namespace MatTransform.Engine.Reading;

/// <summary>What the bytes of a text say.</summary>
/// <param name="HasMark">A byte order mark leaves no doubt.</param>
/// <param name="Multibyte">Characters that only UTF-8 writes like this: ü in two bytes, € in three.</param>
/// <param name="Damaged">Places in a UTF-8 text that are no characters.</param>
internal readonly record struct TextFacts(TextEncoding Encoding, bool HasMark, int Multibyte, int Damaged);

internal static class TextDecoding
{
    static TextDecoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Makes the old Windows encodings known, which .NET does not bring along by itself.</summary>
    public static void Prepare()
    {
    }

    public static Encoding Get(TextEncoding encoding) => encoding switch
    {
        TextEncoding.Utf8 => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        TextEncoding.Utf16 => Encoding.Unicode,
        TextEncoding.Utf16BigEndian => Encoding.BigEndianUnicode,
        _ => Encoding.GetEncoding(1252),
    };

    public static StreamReader Open(Stream stream, Encoding encoding)
    {
        stream.Position = 0;
        return new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: 64 * 1024, leaveOpen: true);
    }

    /// <summary>
    /// The byte order mark decides, then the whole file: the only umlaut may stand in the last row. In a text from old Windows nearly every umlaut is wrong as UTF-8.
    /// When nearly all are right, it is UTF-8 with a damaged place, a name cut off in the middle of an ü for example, and not the other way round.
    /// </summary>
    public static TextFacts Examine(Stream stream)
    {
        stream.Position = 0;
        var buffer = new byte[64 * 1024];
        var filled = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        var start = buffer.AsSpan(0, filled);
        if (start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return new TextFacts(TextEncoding.Utf16, HasMark: true, 0, 0);
        }

        if (start.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return new TextFacts(TextEncoding.Utf16BigEndian, HasMark: true, 0, 0);
        }

        if (Utf16WithoutMark(start) is { } wide)
        {
            return new TextFacts(wide, HasMark: false, 0, 0);
        }

        var hasMark = start.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]);
        int multibyte = 0, damaged = 0;
        while (filled > 0)
        {
            var isLast = filled < buffer.Length;
            var rest = Count(buffer.AsSpan(0, filled), isLast, ref multibyte, ref damaged);
            if (isLast)
            {
                break;
            }

            // a character may be cut in two by the end of the buffer
            buffer.AsSpan(filled - rest, rest).CopyTo(buffer);
            filled = rest + stream.ReadAtLeast(buffer.AsSpan(rest), buffer.Length - rest, throwOnEndOfStream: false);
        }

        return hasMark || damaged == 0 || multibyte > 2 * damaged
            ? new TextFacts(TextEncoding.Utf8, hasMark, multibyte, damaged)
            : new TextFacts(TextEncoding.Windows1252, HasMark: false, multibyte, 0);
    }

    /// <returns>The number of bytes at the end that wait for the next ones.</returns>
    private static int Count(ReadOnlySpan<byte> bytes, bool isLast, ref int multibyte, ref int damaged)
    {
        while (true)
        {
            var next = bytes.IndexOfAnyExceptInRange((byte)0, (byte)0x7F);
            if (next < 0)
            {
                return 0;
            }

            bytes = bytes[next..];
            var status = Rune.DecodeFromUtf8(bytes, out _, out var used);
            if (status == OperationStatus.NeedMoreData && !isLast)
            {
                return bytes.Length;
            }

            multibyte += status == OperationStatus.Done ? 1 : 0;
            damaged += status == OperationStatus.Done ? 0 : 1;
            bytes = bytes[used..];
        }
    }

    /// <summary>In UTF-16 every second byte of Western text is zero, in all other encodings none is.</summary>
    private static TextEncoding? Utf16WithoutMark(ReadOnlySpan<byte> start)
    {
        var length = Math.Min(start.Length, 2000) & ~1;
        int even = 0, odd = 0;
        for (var i = 0; i < length; i += 2)
        {
            even += start[i] == 0 ? 1 : 0;
            odd += start[i + 1] == 0 ? 1 : 0;
        }

        var most = length / 2 * 7 / 10;
        return length < 4 ? null : odd > most && even < most / 4 ? TextEncoding.Utf16 : even > most && odd < most / 4 ? TextEncoding.Utf16BigEndian : null;
    }
}
