namespace MatTransform.Engine.Reading;

/// <summary>
/// The values in an object, a list or an element get columns of their own: <c>pricing / net</c>, and <c>tiers / price</c> beside <c>tiers_2 / price</c>. With hundreds of them nobody would
/// find a price among the columns, so what holds that many stays whole, and no field takes it.
/// </summary>
internal static class ValuesInside
{
    private const int MostInList = 50;
    private const int MostInObject = 250;

    /// <summary>What stands between the name of the object and the one of the value in it.</summary>
    public const string Between = " / ";

    public static string Name(string outer, string inner) => outer + Between + inner;

    /// <summary>The second one of the same name is image_2.</summary>
    public static string Name(string name, int place) => place == 1 ? name : $"{name}_{place}";

    /// <param name="entries">How many of them stand side by side.</param>
    /// <param name="each">How many columns one of them has.</param>
    public static bool Fit(int entries, int each) => (long)entries * each <= (entries > 1 ? MostInList : MostInObject);

    /// <summary>What the list takes away from the room around it when it does not fit: all of it.</summary>
    public const int TooMany = MostInObject + 1;
}
