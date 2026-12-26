using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

public sealed class ValueTests
{
    [Theory]
    [InlineData("12", "12")]
    [InlineData("12,50", "12.5")]
    [InlineData("1.249,00", "1249")]
    [InlineData("1.234", "1234")]
    [InlineData("1.234.567,8", "1234567.8")]
    [InlineData("1 234,5", "1234.5")]
    [InlineData("-3,5", "-3.5")]
    [InlineData("3,5-", "-3.5")]
    [InlineData("–3,5", "-3.5")]
    [InlineData("+7", "7")]
    [InlineData(",5", "0.5")]
    [InlineData("007", "7")]
    [InlineData("  42  ", "42")]
    public void German_numbers(string text, string expected) => Assert.Equal(expected, NumberReader.Read(text, NumberStyle.German).Value.AsText());

    [Theory]
    [InlineData("1,249.00", "1249")]
    [InlineData("12.50", "12.5")]
    [InlineData("1,234", "1234")]
    [InlineData("1'234.5", "1234.5")]
    public void English_numbers(string text, string expected) => Assert.Equal(expected, NumberReader.Read(text, NumberStyle.English).Value.AsText());

    [Theory]
    [InlineData("12.50", NumberStyle.German, ProblemCode.EnglishNumber)]
    [InlineData("1,249.00", NumberStyle.German, ProblemCode.EnglishNumber)]
    [InlineData("12,50", NumberStyle.English, ProblemCode.GermanNumber)]
    [InlineData("1.2.3", NumberStyle.German, ProblemCode.NotANumber)]
    [InlineData("12.34.567", NumberStyle.German, ProblemCode.NotANumber)]
    [InlineData("auf Anfrage", NumberStyle.German, ProblemCode.NotANumber)]
    [InlineData("12 Stk.", NumberStyle.German, ProblemCode.NotANumber)]
    [InlineData("-5-", NumberStyle.German, ProblemCode.NotANumber)]
    [InlineData("-", NumberStyle.German, ProblemCode.NotANumber)]
    [InlineData("1e5", NumberStyle.German, ProblemCode.NotANumber)]
    [InlineData("99999999999999999999999999999999", NumberStyle.German, ProblemCode.NumberTooBig)]
    public void Numbers_are_never_guessed(string text, NumberStyle style, ProblemCode expected) => Assert.Equal(expected, NumberReader.Read(text, style).Problem?.Code);

    [Theory]
    [InlineData("10 Stk.", "10")]
    [InlineData("ab 1.000 Stück", "1.000")]
    [InlineData("2,5 kg", "2,5")]
    [InlineData("LV-10", "10")]
    [InlineData("-5 °C", "-5")]
    [InlineData("2-3 Tage", "2")]
    [InlineData("ohne", null)]
    [InlineData("$.99", ".99")]
    [InlineData("ab ,50 €", ",50")]
    [InlineData("EUR.50", ".50")]
    [InlineData("Nr.5", "5")]
    [InlineData("($12.50)", "-12.50")]
    [InlineData("(12,50) €", "-12,50")]
    [InlineData("Karton (12,50 €)", "12,50")]
    [InlineData("(10)", "10")]
    [InlineData("–12,50 €", "-12,50")]
    [InlineData("12,– €", "12")]
    [InlineData("12,50 €-", "-12,50")]
    [InlineData("-PLN 12,50", "-12,50")]
    [InlineData("12,50- zł", "-12,50")]
    [InlineData("10-STK", "10")]
    [InlineData("1.250,- €/Stück", "1.250,00")]
    [InlineData("CHF 1'250.-", "1'250")]
    public void First_number_in_a_text(string text, string? expected) => Assert.Equal(expected, NumberInText.Find(text)?.Number);

    [Theory]
    [InlineData("1 250", false)]
    [InlineData("EUR 1 250", false)]
    [InlineData("1 250,-", false)]
    [InlineData("1 250 Kč", false)]
    [InlineData("10 500 STK", true)]
    [InlineData("ab 10 500", true)]
    public void A_blank_divides_groups_or_two_numbers(string text, bool expected) => Assert.Equal(expected, NumberInText.Find(text)!.Value.Unclear);

    [Theory]
    [InlineData("12,50 €/Stück", "eur")]
    [InlineData("EUR 12,50/1 Stk.", "eur")]
    [InlineData("12,50 €/100 Stk.", "eur/100stk")]
    [InlineData("12,50 €/100", "eur/100stk")]
    [InlineData("EUR 12,50 / 100 St", "eur/100stk")]
    [InlineData("12,50 €/100 g", "eur/100g")]
    [InlineData("12,50 €/kg", "eur/kg")]
    [InlineData("10 Stück", "stk")]
    [InlineData("8 l/min", "l/min")]
    [InlineData("3/4 Zoll", "")]
    public void The_unit_of_a_number(string text, string expected) => Assert.Equal(expected, NumberInText.Find(text)!.Value.Unit);

    [Theory]
    [InlineData("2,49 €", "2,49")]
    [InlineData("€2,49", "2,49")]
    [InlineData("EUR 12.50", "12.50")]
    [InlineData("310 g", "310")]
    [InlineData("12,50 €/Stk.", "12,50")]
    [InlineData("F-4410", "F-4410")]
    [InlineData("160 x 80", "160 x 80")]
    public void Units_do_not_hide_a_number(string text, string expected) => Assert.Equal(expected, NumberReader.WithoutUnit(text));

    [Theory]
    [InlineData("05.04.2026", "2026-04-05")]
    [InlineData("5.4.26", "2026-04-05")]
    [InlineData("05/04/2026", "2026-04-05")]
    [InlineData("2026-04-05", "2026-04-05")]
    [InlineData("20260405", "2026-04-05")]
    [InlineData("2026/04/05", "2026-04-05")]
    [InlineData("31.01.2027 08:15", "2027-01-31 08:15:00")]
    [InlineData("2027-01-31T08:15:30Z", "2027-01-31 08:15:30")]
    [InlineData("46388", "2027-01-01")]
    [InlineData("29.02.2028", "2028-02-29")]
    [InlineData("15.03.98", "1998-03-15")]
    [InlineData("15.03.49", "2049-03-15")]
    [InlineData("31.12.99", "2099-12-31")] // means "for ever"
    [InlineData("5. April 2026", "2026-04-05")]
    [InlineData("05-Apr-26", "2026-04-05")]
    [InlineData("Apr 5, 2026", "2026-04-05")]
    [InlineData("1. März 2027 08:15", "2027-03-01 08:15:00")]
    [InlineData("31 DEZ 2026", "2026-12-31")]
    [InlineData("05/04/2026 12:30 AM", "2026-04-05 00:30:00")]
    public void Dates_with_the_day_first(string text, string expected) => Assert.Equal(expected, DateReader.Read(text, DateStyle.DayFirst).Value.AsText());

    [Theory]
    [InlineData("05/04/2026", "2026-05-04")]
    [InlineData("05.04.2026", "2026-04-05")] // with points the day is always first
    [InlineData("1/31/2026 12:00:00 AM", "2026-01-31")]
    [InlineData("1/31/2026 12:15 PM", "2026-01-31 12:15:00")]
    [InlineData("1/31/2026 1:15 pm", "2026-01-31 13:15:00")]
    public void Dates_with_the_month_first(string text, string expected) => Assert.Equal(expected, DateReader.Read(text, DateStyle.MonthFirst).Value.AsText());

    [Theory]
    [InlineData("31.02.2026")]
    [InlineData("29.02.2027")]
    [InlineData("13/13/2026")]
    [InlineData("morgen")]
    [InlineData("12")]
    [InlineData("99999")]
    [InlineData("05.04-2026")]
    [InlineData("31. April 2026")]
    [InlineData("5. Apfel 2026")]
    [InlineData("April 2026")]
    [InlineData("05.04.2026 13:00 PM")]
    public void No_dates(string text) => Assert.Equal(ProblemCode.NotADate, DateReader.Read(text, DateStyle.DayFirst).Problem?.Code);

    [Theory]
    [InlineData("4006381333931", null)]
    [InlineData("400638 1333931", null)]
    [InlineData("96385074", null)]
    [InlineData("4006381333932", ProblemCode.GtinCheckDigit)]
    [InlineData("12345", ProblemCode.NotAGtin)]
    [InlineData("400638133393X", ProblemCode.NotAGtin)]
    [InlineData("0000000000000", ProblemCode.NotAGtin)]
    [InlineData("00000000", ProblemCode.NotAGtin)]
    public void Gtins(string text, ProblemCode? expected) => Assert.Equal(expected, Gtin.Read(Value.Of(text)).Problem?.Code);

    [Fact]
    public void A_wrong_check_digit_is_only_a_hint()
    {
        var read = Gtin.Read(Value.Of("4006381333932"));
        Assert.Equal("4006381333932", read.Value.AsText());
        Assert.False(read.Problem!.Blocks);
    }

    [Theory]
    [InlineData("Ja", true)]
    [InlineData("x", true)]
    [InlineData("TRUE", true)]
    [InlineData("12", true)]
    [InlineData("0", false)]
    [InlineData("-", false)]
    [InlineData("falsch", false)]
    public void Yes_and_no(string text, bool expected) => Assert.Equal(Value.Of(expected), YesNoReader.Read(Value.Of(text), NumberStyle.German).Value);

    [Fact]
    public void Half_a_cent_goes_up() => Assert.Equal(0.01m, Decimals.Round(0.005m, 2));

    [Theory]
    [InlineData(12.3, "12.3")]
    [InlineData(0.1 + 0.2, "0.3")]
    [InlineData(4006381333931d, "4006381333931")]
    public void Excel_numbers_lose_their_binary_tail(double number, string expected) => Assert.Equal(expected, Decimals.FromDouble(number).AsText());
}
