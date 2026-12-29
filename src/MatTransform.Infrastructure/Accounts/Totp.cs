using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>The codes of an authenticator app: six digits, a new one every 30 seconds (RFC 6238).</summary>
internal static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int Digits = 6;
    private const int Seconds = 30;
    private const int KeyBytes = 20;

    /// <summary>A new key, written with letters and digits the way the apps take it.</summary>
    public static string NewKey()
    {
        var bytes = RandomNumberGenerator.GetBytes(KeyBytes);
        return string.Create(KeyBytes * 8 / 5, bytes, (text, key) =>
        {
            for (var i = 0; i < text.Length; i++)
            {
                var (at, shift) = (i * 5 / 8, 11 - (i * 5 % 8));
                var pair = (key[at] << 8) | (at + 1 < key.Length ? key[at + 1] : 0);
                text[i] = Alphabet[(pair >> shift) & 31];
            }
        });
    }

    /// <summary>What stands in the picture that the app reads.</summary>
    public static string AddressOf(string key, string email) => $"otpauth://totp/MatTransform:{Uri.EscapeDataString(email)}?secret={key}&issuer=MatTransform";

    /// <summary>Checks a code. The step before and the one after count too, because clocks differ and typing takes time.</summary>
    /// <param name="last">The step of the last code that was used: that one and older ones no longer work.</param>
    /// <returns>The step of the code, or nothing.</returns>
    public static long? Check(string key, string code, long last, DateTime now)
    {
        var step = StepOf(now);
        for (var at = step - 1; at <= step + 1; at++)
        {
            if (at > last && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(CodeAt(key, at)), System.Text.Encoding.UTF8.GetBytes(code)))
            {
                return at;
            }
        }

        return null;
    }

    public static long StepOf(DateTime now) => (long)(now - DateTime.UnixEpoch).TotalSeconds / Seconds;

    public static string CodeAt(string key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
#pragma warning disable CA5350 // the standard asks for SHA-1, and the apps know nothing else
        HMACSHA1.HashData(BytesOf(key), counter, hash);
#pragma warning restore CA5350
        var number = BinaryPrimitives.ReadInt32BigEndian(hash[(hash[^1] & 15)..]) & int.MaxValue;
        return (number % (int)Math.Pow(10, Digits)).ToString("D" + Digits, CultureInfo.InvariantCulture);
    }

    private static byte[] BytesOf(string key)
    {
        var bytes = new byte[key.Length * 5 / 8];
        var (buffer, bits, at) = (0, 0, 0);
        foreach (var letter in key)
        {
            buffer = ((buffer << 5) | Alphabet.IndexOf(letter, StringComparison.Ordinal)) & 0xFFFF;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes[at++] = (byte)(buffer >> bits);
            }
        }

        return bytes;
    }
}
