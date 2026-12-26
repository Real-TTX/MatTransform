using System.Numerics;

namespace MatTransform.Engine.Values;

/// <summary>How numbers and dates of one column are written.</summary>
/// <param name="NumbersMixed">Both ways of writing numbers occur. The minority is reported at its rows.</param>
/// <param name="DatesMixed">Both orders occur, so some of the ambiguous dates may be read wrongly.</param>
/// <param name="NumbersUnsure">Nothing proves how the column writes numbers. One like 1.234 may mean the other number and gets a hint.</param>
/// <param name="DatesUnsure">Nothing proves how the column writes dates. One like 05/04/2026 may mean the other day and gets a hint.</param>
public sealed record ColumnStyle(NumberStyle Numbers, DateStyle Dates, bool NumbersMixed = false, bool DatesMixed = false, bool NumbersUnsure = false, bool DatesUnsure = false)
{
    public static ColumnStyle Default { get; } = new(NumberStyle.German, DateStyle.DayFirst);

    /// <summary>A field for numbers takes the column, so 12.5 and 12.50 are the same in it. Anywhere else they may be two article numbers.</summary>
    internal bool ForNumbers { get; init; }

    /// <summary>The currency of the prices in the column, and what they are for: eur, eur/100stk. When there are several, that of most prices; empty when there is none.</summary>
    internal string MoneyUnit { get; init; } = string.Empty;

    /// <summary>The ways to read a text: this one, and the other one too when the text has two meanings and nothing says which is right.</summary>
    internal IReadOnlyList<ColumnStyle> Readings(Value value)
    {
        if (value.Kind != ValueKind.Text || value.NumberBehind is not null || !(NumbersUnsure || DatesUnsure))
        {
            return [this];
        }

        var settled = this with { NumbersUnsure = false, DatesUnsure = false };
        var readings = new List<ColumnStyle> { settled };
        if (NumbersUnsure && NumberReader.Evidence(NumberReader.WithoutUnit(value.AsText())) == NumberEvidence.Either)
        {
            readings.Add(settled with { Numbers = Numbers == NumberStyle.German ? NumberStyle.English : NumberStyle.German });
        }

        if (DatesUnsure && DateReader.Evidence(value.AsText()) == DateEvidence.Either)
        {
            readings.Add(settled with { Dates = Dates == DateStyle.DayFirst ? DateStyle.MonthFirst : DateStyle.DayFirst });
        }

        return readings;
    }
}

/// <summary>How much a column has to say about the way the whole file writes numbers. The higher ones are asked first, and the others only when those say nothing.</summary>
internal enum Voice
{
    /// <summary>Article numbers, lists of ids and sizes: 4711.01, 12,45 and 36,5 look like prices and are none.</summary>
    None,

    /// <summary>Behind a text. Only a comma counts, because 4711.01 may be an article number under any name.</summary>
    Text,

    /// <summary>Nobody uses the column. It decides, but it is no proof.</summary>
    Unused,

    /// <summary>By its name or its values it holds prices or weights, whether somebody uses it or not.</summary>
    Price,

    /// <summary>Behind a field for numbers or dates.</summary>
    Field,
}

/// <summary>What the other columns say about a column that proves nothing itself.</summary>
/// <param name="NumbersProven">Columns that certainly hold numbers say so, and none of them says something else.</param>
/// <param name="DatesProven">Columns that certainly hold dates say so, and none says something else.</param>
internal readonly record struct FileStyle(NumberStyle Numbers, DateStyle Dates, bool NumbersProven = false, bool DatesProven = false)
{
    /// <summary>Every column has one vote, however long it is.</summary>
    /// <param name="usual">When nobody says anything, or as many this as that.</param>
    public static FileStyle Vote(IReadOnlyCollection<(StyleScout Scout, Voice Voice)> columns, NumberStyle usual)
    {
        var numbers = Numbers(Voice.Field);
        numbers = numbers.Count > 0 ? numbers : Numbers(Voice.Price);
        var numbersCertain = numbers.Count > 0;
        numbers = numbersCertain ? numbers : [.. Numbers(Voice.Unused), .. Votes(Voice.Text, scout => scout.HasComma ? scout.Numbers : null)];

        var dates = Votes(Voice.Field, scout => scout.Dates);
        var datesCertain = dates.Count > 0;
        dates = datesCertain ? dates : [.. Votes(Voice.Unused, scout => scout.Dates), .. Votes(Voice.Price, scout => scout.Dates)];

        return new FileStyle(Most(numbers) ?? usual, Most(dates) ?? DateStyle.DayFirst, numbersCertain && numbers.Distinct().Count() == 1, datesCertain && dates.Distinct().Count() == 1);

        List<NumberStyle> Numbers(Voice voice) => Votes(voice, scout => scout.Numbers);

        List<T> Votes<T>(Voice voice, Func<StyleScout, T?> vote)
            where T : struct => [.. columns.Where(column => column.Voice == voice).Select(column => vote(column.Scout)).OfType<T>()];
    }

    /// <summary>Null when there are as many this as that.</summary>
    private static T? Most<T>(List<T> votes)
        where T : struct, Enum
    {
        var groups = votes.GroupBy(vote => vote).OrderByDescending(group => group.Count()).ToList();
        return groups.Count == 0 || (groups.Count > 1 && groups[0].Count() == groups[1].Count()) ? null : groups[0].Key;
    }
}

/// <summary>Collects what the values of a column say about its style.</summary>
internal sealed class StyleScout
{
    /// <summary>After so many proofs only a value that could say something new is looked at closely.</summary>
    private const int Enough = 200;

    /// <summary>So many values show what the usual currency of a column is.</summary>
    private const int EnoughForUnit = 1000;

    private readonly NumberCount _alone = new();

    /// <summary>The first numbers of longer texts, "12,50 € je Stück". They only count when the column is meant for numbers: "Version 2.10" says nothing about prices.</summary>
    private readonly NumberCount _within = new();

    private readonly Dictionary<string, int> _moneyUnits = new(StringComparer.Ordinal);
    private int _texts;

    private int _dayFirst;
    private int _monthFirst;

    /// <summary>What most of the numbers in the column say, null when they say nothing.</summary>
    public NumberStyle? Numbers => _alone.Style;

    /// <summary>These numbers have a comma. No article number has one, but ids (12,45) and sizes (36,5) do.</summary>
    public bool HasComma => _alone.Most.Comma;

    /// <summary>These numbers have a currency, or points and commas at once: 1.249,50. Nothing but an amount looks like that.</summary>
    public bool HasAmounts => _alone.Most.Amount;

    public DateStyle? Dates => _dayFirst == _monthFirst ? null : _dayFirst > _monthFirst ? DateStyle.DayFirst : DateStyle.MonthFirst;

    public void Look(Value value)
    {
        if (value.Kind != ValueKind.Text || value.NumberBehind is not null)
        {
            return;
        }

        // without one of these characters a text means the same in every style, and 14 € only tells the currency
        var text = value.AsText();
        var mayBePrice = _texts++ < EnoughForUnit && text.Length <= 64 && NumberInText.MayHoldMoney(text);
        if (text.Length > 64 || !(mayBePrice || text.AsSpan().ContainsAny(".,/-")) || (_alone.Proofs >= Enough && _alone.KnowsAll(text)))
        {
            return;
        }

        var found = (mayBePrice || HasSeparator(text)) && NumberInText.Find(text) is { Unclear: false } number ? number : default;
        if (mayBePrice && found.IsMoney)
        {
            _moneyUnits[found.Unit] = _moneyUnits.GetValueOrDefault(found.Unit) + 1;
        }

        var evidence = found.Number is null ? NumberEvidence.None : NumberReader.Evidence(found.Number);
        if (found.Alone && evidence != NumberEvidence.None)
        {
            _alone.Take(evidence, found);
            return;
        }

        // points and a year in front leave no doubt
        switch (text.AsSpan().ContainsAny('/', '-') ? DateReader.Evidence(text) : DateEvidence.None)
        {
            case DateEvidence.None:
                _within.Take(evidence, found);
                break;
            case DateEvidence.DayFirst:
                _dayFirst++;
                break;
            case DateEvidence.MonthFirst:
                _monthFirst++;
                break;
        }
    }

    /// <summary>A point or a comma beside a digit. All other texts are left alone, because most cells of a list are words.</summary>
    private static bool HasSeparator(string text)
    {
        for (var at = text.AsSpan().IndexOfAny('.', ','); at >= 0 && at < text.Length; at++)
        {
            if (text[at] is '.' or ',' && ((at > 0 && char.IsAsciiDigit(text[at - 1])) || (at + 1 < text.Length && char.IsAsciiDigit(text[at + 1]))))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What the user has fixed counts first, then the column; when it proves nothing, the whole file does.</summary>
    /// <param name="forNumbers">A field for numbers takes the column.</param>
    /// <param name="forWhole">A field for whole numbers takes the column as it is, so 1.250 is not one and a quarter unless the file proves it.</param>
    public ColumnStyle Decide(NumberStyle? fixedNumbers, DateStyle? fixedDates, FileStyle file, bool forNumbers = false, bool forWhole = false)
    {
        var count = forNumbers ? _alone.With(_within) : _alone;
        var numbers = fixedNumbers ?? count.Style ?? (forWhole && !file.NumbersProven ? count.WholeStyle : null) ?? file.Numbers;
        var (numbersMixed, datesMixed) = (count.IsMixed, _dayFirst > 0 && _monthFirst > 0);
        return new ColumnStyle(
            numbers,
            fixedDates ?? Dates ?? file.Dates,
            numbersMixed,
            datesMixed,
            NumbersUnsure: fixedNumbers is null && (count.Proofs == 0 ? !file.NumbersProven : numbersMixed || count.HasOddOnes(numbers)),
            DatesUnsure: fixedDates is null && (_dayFirst + _monthFirst == 0 ? !file.DatesProven : datesMixed))
        {
            ForNumbers = forNumbers,
            MoneyUnit = _moneyUnits.Count == 0 ? string.Empty : _moneyUnits.MaxBy(unit => unit.Value).Key,
        };
    }

    private sealed class NumberCount
    {
        private Tally _german;
        private Tally _english;

        /// <summary>How many places the proofs have behind the decimal sign, one bit for each number of places.</summary>
        private int _places;

        // numbers like 1.234 and 1,234
        private Thousands _withPoint;
        private Thousands _withComma;

        public int Proofs => _german.Count + _english.Count;

        public bool IsMixed => _german.Count > 0 && _english.Count > 0;

        public NumberStyle? Style => _german.Count == _english.Count ? null : _german.Count > _english.Count ? NumberStyle.German : NumberStyle.English;

        public Tally Most => Style == NumberStyle.German ? _german : _english;

        /// <summary>
        /// The style in which all numbers are whole: 1.250 pieces are a thousand and not one and a quarter. 5.000 says nothing, many programs write five pieces like that,
        /// so it needs more of the others. Null when they do not agree.
        /// </summary>
        public NumberStyle? WholeStyle => (_withPoint.AreGroups, _withComma.AreGroups) switch
        {
            (true, false) => NumberStyle.German,
            (false, true) => NumberStyle.English,
            _ => null,
        };

        public void Take(NumberEvidence evidence, NumberInText found)
        {
            var number = found.Number;
            switch (evidence)
            {
                case NumberEvidence.German:
                    _german = _german.And(found);
                    CountPlaces(number, ',');
                    break;
                case NumberEvidence.English:
                    _english = _english.And(found);
                    CountPlaces(number, '.');
                    break;
                case NumberEvidence.Either when number.Contains('.', StringComparison.Ordinal):
                    _withPoint = _withPoint.And(number);
                    break;
                case NumberEvidence.Either:
                    _withComma = _withComma.And(number);
                    break;
            }
        }

        public NumberCount With(NumberCount other) => new()
        {
            _german = _german.And(other._german),
            _english = _english.And(other._english),
            _places = _places | other._places,
            _withPoint = _withPoint.And(other._withPoint),
            _withComma = _withComma.And(other._withComma),
        };

        /// <summary>
        /// All prices are like 99.90, and then there is a 1.450. It fits the style and is most likely one thousand four hundred and fifty all the same.
        /// So is a 1.450 beside 99.9 and 49.95: who leaves the zeros out writes 1.45. Only proofs with three places make it believable.
        /// </summary>
        public bool HasOddOnes(NumberStyle style)
        {
            var (count, zeros, _) = style == NumberStyle.English ? _withPoint : _withComma;
            return count > 0 && _places != 0 && (_places & (1 << 3)) == 0 && (zeros > 0 || BitOperations.IsPow2(_places));
        }

        /// <summary>12,50 after two hundred of its kind. A 1,450 is worth a look, and so is everything with a point.</summary>
        public bool KnowsAll(string text)
        {
            var last = text.AsSpan().LastIndexOfAny('.', ',');
            if (IsMixed || last < 0 || text[last] != (_german.Count > 0 ? ',' : '.') || text.AsSpan(0, last).Contains(text[last]))
            {
                return false;
            }

            var digits = 0;
            while (last + 1 + digits < text.Length && char.IsAsciiDigit(text[last + 1 + digits]))
            {
                digits++;
            }

            return digits is 1 or 2 && (_places & (1 << digits)) != 0;
        }

        private void CountPlaces(string number, char decimalSign)
        {
            var at = number.LastIndexOf(decimalSign);
            _places |= at < 0 ? 0 : 1 << Math.Min(number.Length - at - 1, 5);
        }
    }

    /// <summary>The numbers that can only be read in one of the two styles.</summary>
    /// <param name="Comma">One of them has a comma.</param>
    /// <param name="Amount">One of them has a currency, or a point and a comma.</param>
    private readonly record struct Tally(int Count, bool Comma, bool Amount)
    {
        public Tally And(NumberInText found)
        {
            var comma = found.Number.Contains(',', StringComparison.Ordinal);
            return And(new Tally(1, comma, found.IsMoney || (comma && found.Number.Contains('.', StringComparison.Ordinal))));
        }

        public Tally And(Tally other) => new(Count + other.Count, Comma || other.Comma, Amount || other.Amount);
    }

    /// <summary>The numbers like 1.234, which mean something else in each style.</summary>
    /// <param name="Zeros">Those with a zero at the end: 1.450.</param>
    /// <param name="Round">Those with three of them: 5.000.</param>
    private readonly record struct Thousands(int Count, int Zeros, int Round)
    {
        public bool AreGroups => Count - Round > Round;

        public Thousands And(string number) => And(new Thousands(1, number.EndsWith('0') ? 1 : 0, number.EndsWith("000", StringComparison.Ordinal) ? 1 : 0));

        public Thousands And(Thousands other) => new(Count + other.Count, Zeros + other.Zeros, Round + other.Round);
    }
}
