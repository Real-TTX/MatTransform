using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Values;

namespace MatTransform.Engine.Tests;

public sealed class StepTests
{
    public static TheoryData<string, Step, string> TextCases => new()
    {
        { "  Ordner   A4 ", new TidySpaces(), "Ordner A4" },
        { "2,49 €", new RemoveText("€"), "2,49" },
        { "310 G", new RemoveText("g"), "310" },
        { "LV-10021", new CutOff(Side.Start, 3), "10021" },
        { "10021-X", new CutOff(Side.End, 2), "10021" },
        { "ab", new CutOff(Side.Start, 5), "" },
        { "F-4410", new DigitsOnly(), "4410" },
        { "a-b-c", new ReplaceText("-", "/"), "a/b/c" },
        { "weiß", new ChangeCase(LetterCase.Upper), "WEIß" },
        { "ORDNER blau", new ChangeCase(LetterCase.FirstUpper), "Ordner blau" },
        { "10021", new PutInFront("LV-"), "LV-10021" },
        { "FALKNER ", new Translate([new WordPair("Falkner", "Falkner GmbH")]), "Falkner GmbH" },
        { "Pellin", new Translate([new WordPair("Falkner", "Falkner GmbH")]), "Pellin" },
        { "Auf Anfrage", new EmptyWhen("auf anfrage"), "" },
        { "4006381333932", new EmptyWhenGtinWrong(), "" },
        { "4006381333931", new EmptyWhenGtinWrong(), "4006381333931" },
        { "", new WhenEmpty("ohne Marke"), "ohne Marke" },
        { "da", new WhenEmpty("ohne Marke"), "da" },
        { "", new WhenEmptyColumn("w"), "x" },
        { "a", new AppendColumn("w", ", "), "a, x" },
        { "", new AppendColumn("w", ", "), "x" },
        { "egal", new FixedValue("EUR"), "EUR" },
        { "", new PutInFront("LV-"), "" },
        { "Rohr 😀", new CutOff(Side.End, 1), "Rohr " },
        { "😀 Rohr", new CutOff(Side.Start, 1), " Rohr" },
        { "0,00", new EmptyWhen("0"), "" },
        { "0", new EmptyWhen("0,00"), "" },
        { "0 Stk", new EmptyWhen("0"), "" },
        { "10 Stk", new EmptyWhen("10"), "10 Stk" },
        { "19 %", new Translate([new WordPair("19", "voll")]), "voll" },
        { "4711.01", new RemoveText("."), "471101" },
        { "12,5", new Translate([new WordPair("12.50", "A")]), "A" },
        { "0815", new EmptyWhen("815"), "0815" },
        { "00042", new Translate([new WordPair("42", "A")]), "00042" },
        { "1.10", new Translate([new WordPair("1.1", "A"), new WordPair("1.10", "B")]), "B" },
        { "1,10", new Translate([new WordPair("1.1", "A"), new WordPair("1.10", "B")]), "B" },
        { "1.10", new Translate([new WordPair("1.1", "A")]), "1.10" },
        { "01.1", new Translate([new WordPair("1.1", "A")]), "01.1" },
    };

    [Theory]
    [MemberData(nameof(TextCases))]
    public void Text_steps(string cell, Step step, string expected) => Assert.Equal(expected, Make.One(FieldType.Text, cell, step).Value.AsText());

    public static TheoryData<string, Step[], string> NumberCases => new()
    {
        { "10 Stk.", [new FirstNumber()], "10" },
        { "ab 1.000 Stück", [new FirstNumber()], "1000" },
        { "420", [new Calculate(Calculation.DividedBy, 1000)], "0.42" },
        { "10", [new Calculate(Calculation.PlusPercent, 19)], "11.9" },
        { "10", [new Calculate(Calculation.DividedBy, 3)], "3.3333333333" },
        { "2,345", [new RoundTo(2)], "2.35" },
        { "-5", [new KeepBetween(0, 255)], "0" },
        { "300", [new KeepBetween(0, 255)], "255" },
        { "12.50", [new ReadNumber(NumberStyle.English)], "12.5" },
        { "", [new FixedValue("19,5")], "19.5" },
        { "", [new FixedValue("19.5")], "19.5" },
        { "", [new FixedValue("1.250")], "1250" },
        { "", [new FixedValue("1,250")], "1.25" },
        { "Ja", [new ReadYesNo()], "1" },
        { "1.450", [new ReplaceText(".", ",")], "1.45" }, // a column that was taken for a German one
        { "1.249,50", [new ReplaceText(".", ",")], "1249.5" },
        { "12,50", [new RemoveText(",")], "12.5" },
        { "12,50", [new RemoveText(","), new Calculate(Calculation.Times, 2)], "25" },
    };

    [Theory]
    [MemberData(nameof(NumberCases))]
    public void Number_steps(string cell, Step[] steps, string expected) => Assert.Equal(expected, Make.One(FieldType.Number, cell, steps).Value.AsText());

    [Fact]
    public void Steps_report_what_they_cannot_do()
    {
        Assert.Equal(ProblemCode.NotANumber, Make.One(FieldType.Number, "viele", new FirstNumber()).Problem?.Code);
        Assert.Equal(ProblemCode.DivideByZero, Make.One(FieldType.Number, "5", new Calculate(Calculation.DividedBy, 0)).Problem?.Code);
        Assert.Equal(ProblemCode.NotANumber, Make.One(FieldType.Number, "auf Anfrage", new RoundTo(2)).Problem?.Code);
        Assert.Equal(ProblemCode.NotADate, Make.One(FieldType.Date, "morgen", new ReadDate(DateStyle.DayFirst)).Problem?.Code);
    }

    [Fact]
    public void No_step_runs_after_a_problem() => Assert.Equal(ProblemCode.EnglishNumber, Make.One(FieldType.Text, "12.50", new ReadNumber(NumberStyle.German), new WhenEmpty("0")).Problem?.Code);

    [Fact]
    public void Text_steps_leave_decimals_dates_and_yes_or_no_alone()
    {
        using var table = Make.File(Make.Excel(("a", false, [["v", "w", "x"], [12.5, new DateTime(2027, 1, 2), true]])), "list.xlsx");
        Step[] steps = [new CutOff(Side.Start, 1), new DigitsOnly(), new ReplaceText(".", "")];
        var run = Make.Run(table, new Profile { Fields = [new("v", "v") { Steps = steps }, new("w", "w") { Steps = steps }, new("x", "x") { Steps = steps }] });
        Assert.Equal(["12.5|2027-01-02|true"], run.Lines());
    }

    [Fact]
    public void Steps_find_numbers_and_dates_from_Excel_however_they_are_typed()
    {
        using var table = Make.Sheet([["a", "b", "c"], [0, new DateTime(9999, 12, 31), 12.5], [1, new DateTime(2027, 1, 2), 13]]);
        var profile = new Profile { Fields = [new("a", "a") { Steps = [new EmptyWhen("0,00")] }, new("b", "b") { Steps = [new EmptyWhen("31.12.9999")] }, new("c", "c") { Steps = [new Translate([new WordPair("12,5", "groß")])] }] };
        Assert.Equal(["||groß", "1|2027-01-02|13"], Make.Run(table, profile).Lines());
    }

    [Fact]
    public void Another_column_brings_its_own_way_of_writing_numbers()
    {
        using var table = Make.Csv("v;w\n12,50;12.50\n;1,249.00");
        var run = Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = [new WhenEmptyColumn("w")] }] }, fields: Make.Field("f", FieldType.Money));
        Assert.Equal(["12.5", "1249"], run.Lines());
        Assert.Equal(0, run.Check().HeldBack);
    }

    [Fact]
    public void A_sign_in_front_of_another_column_leaves_its_numbers_what_they_are()
    {
        using var table = Make.Csv("v;w\n12.50;1.250\n8.90;2.500");
        TargetField[] fields = [Make.Field("Preis", FieldType.Money), Make.Field("Rabatt", FieldType.Number)];
        var run = Make.Run(table, new Profile { Fields = [new("Preis", "v"), new("Rabatt", "w") { Steps = [new FixedValue("-"), new AppendColumn("w", "")] }] }, null, fields);
        Assert.Equal(["12.5|-1.25", "8.9|-2.5"], run.Lines());
    }

    /// <summary>A habit from other programs. 1,250 kg must not become 1250 on the way.</summary>
    [Theory]
    [InlineData("1,250;12,50;1.249,50", ",", ".", "1.25 12.5 1249.5")]
    [InlineData("1.250;12.50;1,249.50", ".", ",", "1.25 12.5 1249.5")]
    public void Another_decimal_sign_is_no_other_number(string cells, string find, string with, string expected)
    {
        using var table = Make.Csv("v;w\n" + string.Concat(cells.Split(';').Select(cell => $"{cell};x\n")));
        var run = Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = [new RemoveText(with), new ReplaceText(find, with)] }] }, null, Make.Field("f", FieldType.Number));
        Assert.Equal(expected.Split(' '), run.Lines());
    }

    [Fact]
    public void Shared_steps_run_first_skip_empty_values_and_can_be_left_out()
    {
        using var table = Make.Csv("a;b;c\n x ;;5 \n y ;z;6");
        var profile = new Profile
        {
            SharedSteps = [new SharedStep("tidy", new TidySpaces()), new SharedStep("mark", new PutInFront("*"))],
            Fields = [new("a", "a") { Steps = [new PutInFront("-")] }, new("b", "b") { WithoutShared = ["mark"] }, new("c", "c")],
        };
        var run = Make.Run(table, profile, null, Make.Field("a"), Make.Field("b"), Make.Field("c", FieldType.WholeNumber));
        Assert.Equal(["-*x||5", "-*y|z|6"], run.Lines());
        Assert.Equal(["-*x||", "-*y|z|"], Make.Run(table, profile with { SharedForAllFields = true }, null, Make.Field("a"), Make.Field("b"), Make.Field("c", FieldType.WholeNumber)).Lines());
    }

    [Fact]
    public void Saved_steps_work_and_a_circle_ends()
    {
        var library = new RuleLibrary
        {
            Steps = new Dictionary<string, IReadOnlyList<Step>>
            {
                ["Preis"] = [new RemoveText("€"), new SavedSteps("Runden")],
                ["Runden"] = [new RoundTo(1)],
                ["Kreis"] = [new SavedSteps("Kreis")],
            },
        };
        using var table = Make.Csv("v;w\n2,49 €;x");
        Assert.Equal(["2.5"], Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = [new SavedSteps("Preis")] }] }, library, Make.Field("f", FieldType.Number)).Lines());

        // another column counts for a price as well, however the profile comes to it
        using var other = Make.Csv("Nr;Aktion;Liste\nA1;;1,250.50 USD per piece net\nA2;;980.00 USD per piece net");
        Step[] steps = [new WhenEmptyColumn("Liste"), new FirstNumber()];
        var saved = new RuleLibrary { Steps = new Dictionary<string, IReadOnlyList<Step>> { ["Ersatz"] = steps } };
        foreach (var own in new[] { steps, [new SavedSteps("Ersatz")] })
        {
            Assert.Equal(["1250.5", "980"], Make.Run(other, new Profile { Fields = [new("f", "Aktion") { Steps = own }] }, saved, Make.Field("f", FieldType.Money)).Lines());
        }

        var circle = Make.Run(table, new Profile { Fields = [new("f", "v") { Steps = [new SavedSteps("Kreis")] }] }, library, Make.Field("f"));
        Assert.Equal(["Kreis"], circle.MissingRules);
        Assert.Equal(1, circle.Check().HeldBack);
    }

    [Fact]
    public void The_way_of_a_value_can_be_shown()
    {
        using var table = Make.Csv("v;w\n  2,49 €;x");
        var run = Make.Run(
            table,
            new Profile { SharedForAllFields = true, SharedSteps = [new SharedStep("tidy", new TidySpaces())], Fields = [new("f", "v") { Steps = [new RemoveText("€"), new Calculate(Calculation.Times, 2)] }] },
            null,
            Make.Field("f", FieldType.Money));
        var trace = run.Trace(run.Rows().First(), "f");
        Assert.Equal("  2,49 €", trace.Start.AsText());
        Assert.Equal(["2,49 €", "2,49", "4.98"], trace.Steps.Select(step => step.After.Value.AsText()));
        Assert.Equal([true, false, false], trace.Steps.Select(step => step.Shared));
        Assert.Equal(4.98m, trace.Result.Value.Number);
        Assert.Equal(4.98m, trace.Final.Number);
    }

    [Fact]
    public void A_shared_step_that_speaks_of_another_column_is_named()
    {
        using var table = Make.Csv("Nr;Farbe\nA1;rot");
        var library = new RuleLibrary { Steps = new Dictionary<string, IReadOnlyList<Step>> { ["Nummer"] = [new TidySpaces(), new WhenEmptyColumn("Ersatz")] } };
        SharedStep[] shared = [new("a", new AppendColumn("Farbe", " ")), new("b", new SavedSteps("Nummer")), new("c", new TidySpaces()), new("d", new AppendColumn("Farbe", " ") { Off = true })];
        var run = Make.Run(table, new Profile { SharedSteps = shared, Fields = [new("Nr", "Nr")] }, library, Make.Field("Nr"));
        Assert.Equal(["a", "b"], run.IdleSteps);
        Assert.Empty(run.MissingColumns);
        Assert.Equal(["A1"], run.Lines());
    }
}
