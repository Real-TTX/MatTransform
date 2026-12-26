using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MatTransform.Infrastructure.Accounts;

/// <summary>Random tokens for cookies. The program hands out the token once; the database knows only its hash.</summary>
internal static class Secrets
{
    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
