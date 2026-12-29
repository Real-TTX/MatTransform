using MatTransform.Infrastructure.Accounts;

namespace MatTransform.Web.Infrastructure;

/// <summary>The way back in when no administrator can sign in any more (<c>--password-link ada@example.com</c>): a link for a new password, written to the shell on the server.</summary>
internal static class PasswordLink
{
    public const string Argument = "--password-link";

    /// <returns>The exit code of the program.</returns>
    public static async Task<int> WriteAsync(IServiceScopeFactory scopes, string email, TextWriter output)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<ResetService>().MakeInShellAsync(email) is not { } link)
        {
            await output.WriteLineAsync("There is no account with this address that may sign in.");
            return 1;
        }

        await output.WriteLineAsync("This link sets a new password. It works once and for an hour:");
        await output.WriteLineAsync(link.StartsWith('/') ? $"http://<the address of the app>{link}" : link);
        return 0;
    }
}
