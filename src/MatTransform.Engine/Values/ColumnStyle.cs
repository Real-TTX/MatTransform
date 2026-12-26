namespace MatTransform.Engine.Values;

/// <summary>How numbers and dates of one column are written.</summary>
/// <param name="NumbersMixed">Both ways of writing numbers occur. The minority is reported at its rows.</param>
/// <param name="DatesMixed">Both orders occur, so some of the ambiguous dates may be read wrongly.</param>
/// <param name="NumbersUnsure">There are numbers like 1.234 that may mean the other number. Every one of them gets a hint.</param>
/// <param name="DatesUnsure">There are dates like 05/04/2026 that may mean the other day. Every one of them gets a hint.</param>
public sealed record ColumnStyle(NumberStyle Numbers, DateStyle Dates, bool NumbersMixed = false, bool DatesMixed = false, bool NumbersUnsure = false, bool DatesUnsure = false)
{
    public static ColumnStyle Default { get; } = new(NumberStyle.German, DateStyle.DayFirst);
}

/// <summary>What the other columns say about a column that proves nothing itself.</summary>
/// <param name="NumbersProven">Columns that certainly hold numbers say so, and none says something else.</param>
/// <param name="DatesProven">The same for dates.</param>
internal readonly record struct FileStyle(NumberStyle Numbers, DateStyle Dates, bool NumbersProven = false, bool DatesProven = false)
{
    /// <summary>Every column has one vote, however long it is: a list of article numbers like 4711.01 does not outvote the prices.</summary>
    /// <param name="sure">Columns that hold numbers or dates for sure.</param>
    /// <param name="others">Asked when the first ones say nothing. They decide but prove nothing.</param>
    /// <param name="otherwise">When nobody says anything, or as many this as that.</param>
    public static FileStyle Vote(IEnumerable<StyleScout> sure, IEnumerable<StyleScout> others, NumberStyle otherwise)
    {
        int german = 0, english = 0, dayFirst = 0, monthFirst = 0;
        Count(sure);
        var (numbersProven, datesProven) = (german + english > 0 && (german == 0 || english == 0), dayFirst + monthFirst > 0 && (dayFirst == 0 || monthFirst == 0));
        var (numbersOpen, datesOpen) = (german + english == 0, dayFirst + monthFirst == 0);
        foreach (var scout in others)
        {
            german += numbersOpen && scout.German > scout.English ? 1 : 0;
            english += numbersOpen && scout.English > scout.German ? 1 : 0;
            dayFirst += datesOpen && scout.DayFirst > scout.MonthFirst ? 1 : 0;
            monthFirst += datesOpen && scout.MonthFirst > scout.DayFirst ? 1 : 0;
        }

        return new FileStyle(
            german == english ? otherwise : german > english ? NumberStyle.German : NumberStyle.English,
            monthFirst > dayFirst ? DateStyle.MonthFirst : DateStyle.DayFirst,
            numbersProven,
            datesProven);

        void Count(IEnumerable<StyleScout> scouts)
        {
            foreach (var scout in scouts)
            {
                german += scout.German > scout.English ? 1 : 0;
                english += scout.English > scout.German ? 1 : 0;
                dayFirst += scout.DayFirst > scout.MonthFirst ? 1 : 0;
                monthFirst += scout.MonthFirst > scout.DayFirst ? 1 : 0;
            }
        }
    }
}

/// <summary>Collects what the values of a column say about its style.</summary>
internal sealed class StyleScout
{
    /// <summary>After so many proofs only a value that could say something new is looked at closely.</summary>
    private const int Enough = 200;
    private const int Different = -1;

    private int _eitherWithPoint;
    private int _eitherWithComma;
    private int _eitherDate;

    /// <summary>How many places the proofs have behind the decimal sign, <see cref="Different"/> when not all the same.</summary>
    private int _places;

    public int German { get; private set; }

    public int English { get; private set; }

    public int DayFirst { get; private set; }

    public int MonthFirst { get; private set; }

    public void Look(Value value)
    {
        if (value.Kind != ValueKind.Text)
        {
            return;
        }

        // without one of these characters a text means the same in every style
        var text = value.AsText();
        if (text.Length > 64 || !text.AsSpan().ContainsAny(".,/-'’ ") || !text.AsSpan().ContainsAnyInRange('0', '9') || (German + English >= Enough && SaysNothingNew(text)))
        {
            return;
        }

        var number = NumberReader.WithoutUnit(text);
        switch (NumberReader.Evidence(number))
        {
            case NumberEvidence.German:
                German++;
                CountPlaces(number, ',');
                return;
            case NumberEvidence.English:
                English++;
                CountPlaces(number, '.');
                return;
            case NumberEvidence.Either:
                _eitherWithPoint += number.Contains('.', StringComparison.Ordinal) ? 1 : 0;
                _eitherWithComma += number.Contains(',', StringComparison.Ordinal) ? 1 : 0;
                return;
            case NumberEvidence.Plain:
                return;
        }

        // points and a year in front leave no doubt
        if (!text.AsSpan().ContainsAny('/', '-'))
        {
            return;
        }

        switch (DateReader.Evidence(text))
        {
            case DateEvidence.DayFirst:
                DayFirst++;
                break;
            case DateEvidence.MonthFirst:
                MonthFirst++;
                break;
            case DateEvidence.Either:
                _eitherDate++;
                break;
        }
    }

    /// <summary>What the user has fixed counts first, then the column; when it proves nothing, the whole file does.</summary>
    public ColumnStyle Decide(NumberStyle? fixedNumbers, DateStyle? fixedDates, FileStyle file)
    {
        var numbers = fixedNumbers ?? (German == English ? file.Numbers : German > English ? NumberStyle.German : NumberStyle.English);
        var dates = fixedDates ?? (DayFirst == MonthFirst ? file.Dates : DayFirst > MonthFirst ? DateStyle.DayFirst : DateStyle.MonthFirst);
        var (numbersMixed, datesMixed) = (German > 0 && English > 0, DayFirst > 0 && MonthFirst > 0);
        var numbersDoubtful = German + English == 0 ? !file.NumbersProven : numbersMixed || OddPlaces(numbers);
        var datesDoubtful = DayFirst + MonthFirst == 0 ? !file.DatesProven : datesMixed;
        return new ColumnStyle(
            numbers,
            dates,
            numbersMixed,
            datesMixed,
            NumbersUnsure: fixedNumbers is null && _eitherWithPoint + _eitherWithComma > 0 && numbersDoubtful,
            DatesUnsure: fixedDates is null && _eitherDate > 0 && datesDoubtful);
    }

    /// <summary>All prices are like 99.90, and then there is a 1.450. It fits the style and is most likely one thousand four hundred and fifty all the same.</summary>
    private bool OddPlaces(NumberStyle style) => _places is not (0 or Different or 3) && (style == NumberStyle.English ? _eitherWithPoint : _eitherWithComma) > 0;

    private void CountPlaces(string number, char decimalSign)
    {
        var at = number.LastIndexOf(decimalSign);
        if (at < 0)
        {
            return;
        }

        var places = number.AsSpan(at + 1).TrimEnd("-\u2212 ").Length;
        _places = _places == 0 || _places == places ? places : Different;
    }

    /// <summary>12,50 after two hundred of its kind. A 1,450 is worth a look, and so is everything with a point.</summary>
    private bool SaysNothingNew(string text)
    {
        var last = text.AsSpan().LastIndexOfAny('.', ',');
        if ((German > 0 && English > 0) || last < 0 || text[last] != (German > 0 ? ',' : '.') || text.AsSpan(0, last).Contains(text[last]))
        {
            return false;
        }

        var digits = 0;
        while (last + 1 + digits < text.Length && char.IsAsciiDigit(text[last + 1 + digits]))
        {
            digits++;
        }

        return digits is 1 or 2 && (_places == digits || _places == Different);
    }
}
