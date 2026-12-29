using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>Random tokens for cookies and links, and the codes for a lost phone. The program hands them out once; the database knows only their hashes.</summary>
internal static class Secrets
{
    /// <summary>Without letters that look alike.</summary>
    private const string CodeAlphabet = "23456789abcdefghjkmnpqrstuvwxyz";

    private const int CodeBlocks = 3;

    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Like k7mq-2xwd-9rtb.</summary>
    public static string NewCode() => string.Join('-', Enumerable.Range(0, CodeBlocks).Select(_ => RandomNumberGenerator.GetString(CodeAlphabet, 4)));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>The hash of a code, whether it was typed with or without the lines between.</summary>
    public static byte[] HashOfCode(string code) => Hash(string.Concat(code.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant());
}
