using System.Globalization;

namespace MatTransform.Engine.Values;

internal static class Decimals
{
    /// <summary>With a point and without zeros at the end: 12.50 is 12.5.</summary>
    public static string ToText(decimal number) => number.ToString("0.############################", CultureInfo.InvariantCulture);

    /// <summary>Excel keeps numbers in binary: 12.3 is stored as 12.300000000000001. Fifteen digits are what Excel shows and what a decimal takes over.</summary>
    public static Value FromDouble(double number)
    {
        if (double.IsNaN(number) || double.IsInfinity(number))
        {
            return Value.Empty;
        }

        return Math.Abs(number) < 7.9e27 ? Value.Of((decimal)number) : Value.Of(number.ToString("R", CultureInfo.InvariantCulture));
    }

    /// <summary>Half a cent goes away from zero, the way people round.</summary>
    public static decimal Round(decimal number, int places) => Math.Round(number, places, MidpointRounding.AwayFromZero);
}
