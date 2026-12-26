using MatTransform.Infrastructure.Accounts;

namespace MatTransform.Tests.Services.Accounts;

public sealed class InputRulesTests
{
    [Theory]
    [InlineData("Rule.PasswordShort", "")]
    [InlineData("Rule.PasswordShort", "nine char")]
    [InlineData("Rule.PasswordWeak", "password123")]
    [InlineData("Rule.PasswordWeak", "aaaaaaaaaaaa")]
    [InlineData("Rule.PasswordWeak", "1234567890")]
    [InlineData("Rule.PasswordWeak", "tannhof@example.com")]
    [InlineData("Rule.PasswordWeak", "tannhof2026")]
    [InlineData(null, "Start12345")]
    [InlineData(null, "correct horse battery")]
    public void A_password_that_is_easy_to_guess_is_refused(string? key, string password) =>
        Assert.Equal(key, Record.Exception(() => Passwords.Demand(password, "tannhof@example.com")) is RuleException refused ? refused.Key : null);

    [Fact]
    public void A_hash_opens_only_with_its_password()
    {
        var hash = Passwords.Hash("Start12345");
        Assert.True(Passwords.Check(hash, "Start12345"));
        Assert.False(Passwords.Check(hash, "start12345"));
        Assert.False(Passwords.Check(hash, null));
        Assert.False(Passwords.Check(null, "Start12345"));
        Assert.NotEqual(hash, Passwords.Hash("Start12345"));
    }

    [Theory]
    [InlineData("jana@example.com", true)]
    [InlineData(" jana+lists@shop.example.com ", true)]
    [InlineData("jana", false)]
    [InlineData("jana@localhost", false)]
    [InlineData("jana@192.0.2.1", false)]
    [InlineData("jana@example.com.", false)]
    [InlineData("Jana <jana@example.com>", false)]
    [InlineData("jana@example.com\r\nBcc: other@example.com", false)]
    [InlineData("jana@example.com, other@example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void An_address_is_one_that_mail_could_reach(string? text, bool good) => Assert.Equal(good, EmailAddress.TryRead(text, out _));
}
