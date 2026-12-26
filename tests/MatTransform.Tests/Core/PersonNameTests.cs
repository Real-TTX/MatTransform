using MatTransform.Core.Accounts;

namespace MatTransform.Tests.Core;

public sealed class PersonNameTests
{
    [Theory]
    [InlineData("Ada", "Ada")]
    [InlineData("Ada Beispiel", "Ada")]
    [InlineData("  Ada   Beispiel ", "Ada")]
    [InlineData("Anna-Lena Beispiel", "Anna-Lena")]
    [InlineData("Dr. Ada Beispiel", "Ada")]
    [InlineData("Prof. Dr. Ada Beispiel", "Ada")]
    [InlineData("Dipl.-Ing. Ada Beispiel", "Ada")]
    [InlineData("Dr. Beispiel", null)]
    [InlineData("A. Beispiel", null)]
    [InlineData("Dr.", null)]
    [InlineData("Beispiel, Ada", null)]
    [InlineData("Wolfeschlegelsteinhausenberger", null)]
    [InlineData("", null)]
    public void The_greeting_uses_the_first_name_or_none(string name, string? first) => Assert.Equal(first, PersonName.First(name));

    [Theory]
    [InlineData("Ada Beispiel", "Ada Beispiel")]
    [InlineData("Dr. med. Ada Beispiel", "Ada Beispiel")]
    [InlineData("Dr.", "Dr.")]
    public void A_title_is_no_part_of_the_name(string name, string plain) => Assert.Equal(plain, PersonName.Plain(name));
}
