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

/// <summary>What the other columns say about a column that proves nothing itself.</summary>
/// <param name="NumbersProven">Columns that certainly hold numbers or amounts say so, and none says something else.</param>
/// <param name="DatesProven">Columns that certainly hold dates say so, and none says something else.</param>
internal readonly record struct FileStyle(NumberStyle Numbers, DateStyle Dates, bool NumbersProven = false, bool DatesProven = false)
{
    /// <summary>Every column has one vote, however long it is.</summary>
    /// <param name="sure">Columns that hold numbers or dates for sure.</param>
    /// <param name="unused">Asked when the first ones say nothing. They decide, but only what cannot be an article number is a proof.</param>
    /// <param name="texts">Columns behind texts and codes. They are asked together with the unused ones, and only for what cannot be an article number.</param>
    /// <param name="usual">When nobody says anything, or as many this as that.</param>
    public static FileStyle Vote(IReadOnlyCollection<StyleScout> sure, IReadOnlyCollection<StyleScout> unused, IReadOnlyCollection<StyleScout> texts, NumberStyle usual)
    {
        var numbers = sure.Select(scout => scout.Numbers).OfType<NumberStyle>().ToList();
        var numbersCertain = numbers.Count > 0 || unused.Concat(texts).Any(scout => scout.Amounts is not null);
        if (numbers.Count == 0)
        {
            numbers = [.. unused.Select(scout => scout.Numbers).Concat(texts.Select(scout => scout.Amounts)).OfType<NumberStyle>()];
        }

        var dates = sure.Select(scout => scout.Dates).OfType<DateStyle>().ToList();
        var datesCertain = dates.Count > 0;
        if (dates.Count == 0)
        {
            dates = [.. unused.Select(scout => scout.Dates).OfType<DateStyle>()];
        }

        return new FileStyle(Most(numbers) ?? usual, Most(dates) ?? DateStyle.DayFirst, numbersCertain && numbers.Distinct().Count() == 1, datesCertain && dates.Distinct().Count() == 1);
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

    private readonly NumberCount _alone = new();

    /// <summary>The first numbers of longer texts, "12,50 € je Stück". They only count when the column is meant for numbers: "Version 2.10" says nothing about prices.</summary>
    private readonly NumberCount _within = new();

    private int _dayFirst;
    private int _monthFirst;

    /// <summary>What most of the numbers in the column say, null when they say nothing.</summary>
    public NumberStyle? Numbers => _alone.Style;

    /// <summary>The same, but only when the column holds what no article number looks like: a comma, or a currency.</summary>
    public NumberStyle? Amounts => _alone.HasAmounts ? _alone.Style : null;

    public DateStyle? Dates => _dayFirst == _monthFirst ? null : _dayFirst > _monthFirst ? DateStyle.DayFirst : DateStyle.MonthFirst;

    public void Look(Value value)
    {
        if (value.Kind != ValueKind.Text || value.NumberBehind is not null)
        {
            return;
        }

        // without one of these characters a text means the same in every style
        var text = value.AsText();
        if (text.Length > 64 || !text.AsSpan().ContainsAny(".,/-") || (_alone.Proofs >= Enough && _alone.KnowsAll(text)))
        {
            return;
        }

        var found = HasSeparator(text) && NumberInText.Find(text) is { Unclear: false } number ? number : default;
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
    public ColumnStyle Decide(NumberStyle? fixedNumbers, DateStyle? fixedDates, FileStyle file, bool forNumbers = false)
    {
        var count = forNumbers ? _alone.With(_within) : _alone;
        var numbers = fixedNumbers ?? count.Style ?? file.Numbers;
        var (numbersMixed, datesMixed) = (count.IsMixed, _dayFirst > 0 && _monthFirst > 0);
        return new ColumnStyle(
            numbers,
            fixedDates ?? Dates ?? file.Dates,
            numbersMixed,
            datesMixed,
            NumbersUnsure: fixedNumbers is null && (count.Proofs == 0 ? !file.NumbersProven : numbersMixed || count.HasOddOnes(numbers)),
            DatesUnsure: fixedDates is null && (_dayFirst + _monthFirst == 0 ? !file.DatesProven : datesMixed)) { ForNumbers = forNumbers };
    }

    private sealed class NumberCount
    {
        private int _german;
        private int _english;
        private bool _germanAmounts;
        private bool _englishAmounts;

        /// <summary>How many places the proofs have behind the decimal sign, one bit for each number of places.</summary>
        private int _places;

        // numbers like 1.234, and whether one of them ends with a zero
        private (bool Seen, bool Zero) _eitherWithPoint;
        private (bool Seen, bool Zero) _eitherWithComma;

        public int Proofs => _german + _english;

        public bool IsMixed => _german > 0 && _english > 0;

        public NumberStyle? Style => _german == _english ? null : _german > _english ? NumberStyle.German : NumberStyle.English;

        public bool HasAmounts => Style == NumberStyle.German ? _germanAmounts : _englishAmounts;

        public void Take(NumberEvidence evidence, NumberInText found)
        {
            var number = found.Number;
            switch (evidence)
            {
                case NumberEvidence.German:
                    _german++;
                    _germanAmounts |= IsAmount(found);
                    CountPlaces(number, ',');
                    break;
                case NumberEvidence.English:
                    _english++;
                    _englishAmounts |= IsAmount(found);
                    CountPlaces(number, '.');
                    break;
                case NumberEvidence.Either when number.Contains('.', StringComparison.Ordinal):
                    _eitherWithPoint = (true, _eitherWithPoint.Zero || number[^1] == '0');
                    break;
                case NumberEvidence.Either:
                    _eitherWithComma = (true, _eitherWithComma.Zero || number[^1] == '0');
                    break;
            }
        }

        public NumberCount With(NumberCount other) => new()
        {
            _german = _german + other._german,
            _english = _english + other._english,
            _germanAmounts = _germanAmounts || other._germanAmounts,
            _englishAmounts = _englishAmounts || other._englishAmounts,
            _places = _places | other._places,
            _eitherWithPoint = (_eitherWithPoint.Seen || other._eitherWithPoint.Seen, _eitherWithPoint.Zero || other._eitherWithPoint.Zero),
            _eitherWithComma = (_eitherWithComma.Seen || other._eitherWithComma.Seen, _eitherWithComma.Zero || other._eitherWithComma.Zero),
        };

        /// <summary>
        /// All prices are like 99.90, and then there is a 1.450. It fits the style and is most likely one thousand four hundred and fifty all the same.
        /// So is a 1.450 beside 99.9 and 49.95: who leaves the zeros out writes 1.45. Only proofs with three places make it believable.
        /// </summary>
        public bool HasOddOnes(NumberStyle style)
        {
            var (seen, zero) = style == NumberStyle.English ? _eitherWithPoint : _eitherWithComma;
            return seen && _places != 0 && (_places & (1 << 3)) == 0 && (zero || BitOperations.IsPow2(_places));
        }

        /// <summary>12,50 after two hundred of its kind. A 1,450 is worth a look, and so is everything with a point.</summary>
        public bool KnowsAll(string text)
        {
            var last = text.AsSpan().LastIndexOfAny('.', ',');
            if (IsMixed || last < 0 || text[last] != (_german > 0 ? ',' : '.') || text.AsSpan(0, last).Contains(text[last]))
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

        private static bool IsAmount(NumberInText found) => found.IsMoney || found.Number.Contains(',', StringComparison.Ordinal);

        private void CountPlaces(string number, char decimalSign)
        {
            var at = number.LastIndexOf(decimalSign);
            _places |= at < 0 ? 0 : 1 << Math.Min(number.Length - at - 1, 5);
        }
    }
}
