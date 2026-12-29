using System.Security.Cryptography;
using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Backup;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Profiles;
using MatTransform.Core.Rules;
using MatTransform.Core.Seed;
using MatTransform.Engine.Mapping;
using MatTransform.Engine.Rules;
using MatTransform.Engine.Writing;
using MatTransform.Tests.Structure;
using MatTransform.Tests.Support;

namespace MatTransform.Tests.Core.Backup;

/// <summary>The file of a backup: either all of it is right, or nothing of it is taken.</summary>
public sealed class BackupFileTests
{
    private static readonly BackupContent Whole = Content();

    static BackupFileTests() => AllTexts.Load();

    [Fact]
    public void Everything_there_can_be_comes_back_as_it_was()
    {
        Assert.Empty(Examples.Missing());
        Assert.Equal(Backups.Text(Whole), Backups.Text(Backups.Read(Backups.Write(Whole))));
    }

    /// <summary>
    /// A backup of the first release, as it lies in somebody's folder. It has to be readable for as long as the format is number 1. Never write this file anew to make the test pass: when the
    /// program writes something else now, the format has changed.
    /// </summary>
    [Fact]
    public void A_backup_of_the_first_release_is_still_read()
    {
        var file = File.ReadAllBytes(Path.Combine(Repository.Root, "tests", "MatTransform.Tests", "Core", "Backup", "format1.json"));
        var content = Backups.Read(file);
        Assert.Equal(("Webshop", "Falkner", 2, 100), (content.Targets[0].Name, content.Profiles[0].Name, content.Profiles[0].Versions.Count, content.Settings!.KeepDeliveries));
        Assert.Equal(Encoding.UTF8.GetString(file), Encoding.UTF8.GetString(Backups.Write(content)));
    }

    [Theory]
    [InlineData(Languages.German)]
    [InlineData(Languages.English)]
    public void The_sample_of_a_new_installation_can_be_backed_up(string language)
    {
        var target = SampleTarget.Target(language);
        var content = new BackupContent(BackupKind.Backup, Now, [new BackupTarget(target.Key, target.Name, target.TechnicalName, target.Fields, target.Words,
            [.. SampleTarget.Outputs(language, target).Select(output => new BackupOutput(output.Key, output.Name, output.Content, output.Description))], target.Description)],
            [.. SampleTarget.Rules(language, target).Select(rule => new BackupRule(rule.Key, rule.Name, rule.Stage, rule.Content, rule.Stage == RuleStage.Result ? target.Key : null, rule.Description, rule.TestValues))], []);
        Assert.Equal(Backups.Text(content), Backups.Text(Backups.Read(Backups.Write(content))));
    }

    [Fact]
    public void A_file_that_was_cut_is_refused_wherever_it_was_cut()
    {
        var file = Backups.Write(Whole);
        foreach (var length in Places(file.Length))
        {
            Refused(file[..length]);
        }
    }

    [Fact]
    public void A_file_in_which_one_byte_has_changed_is_refused_wherever_that_is()
    {
        var file = Backups.Write(Whole);
        var random = new Random(4711);
        foreach (var at in Places(file.Length))
        {
            var other = file.ToArray();
            other[at] ^= (byte)random.Next(1, 256);
            Refused(other);
        }
    }

    /// <summary>Whoever writes the fingerprint anew gets as far as the check of what is in it.</summary>
    [Fact]
    public void A_changed_file_with_a_new_fingerprint_is_refused_or_is_right()
    {
        var file = Encoding.UTF8.GetString(Backups.Write(Whole));
        var body = file[..file.LastIndexOf(",\"sha256\"", StringComparison.Ordinal)];
        var random = new Random(42);
        var (refused, taken) = (0, 0);
        foreach (var at in Places(body.Length))
        {
            var changed = random.Next(3) switch
            {
                0 => body.Remove(at, 1),
                1 => body.Insert(at, "\0\"{}[],:0a"[random.Next(9)].ToString()),
                _ => string.Concat(body.AsSpan(0, at), "x\"0,}"[random.Next(5)].ToString(), body.AsSpan(at + 1)),
            };
            try
            {
                var content = Backups.Read(Signed(changed));
                Assert.Equal(Backups.Text(content), Backups.Text(Backups.Read(Backups.Write(content)))); // what is taken is as good as any other
                taken++;
            }
            catch (RuleException)
            {
                refused++;
            }
        }

        Assert.Equal(200, refused + taken);
        Assert.InRange(taken, 1, 199);
    }

    [Theory]
    [InlineData("", "Rule.BackupForeign")]
    [InlineData("sku;name\n1;Hammer", "Rule.BackupForeign")]
    [InlineData("{}", "Rule.BackupForeign")]
    [InlineData("[]", "Rule.BackupForeign")]
    [InlineData("""{"app":"Another","format":1}""", "Rule.BackupForeign")]
    [InlineData("""{"app":1,"format":1}""", "Rule.BackupForeign")]
    [InlineData("""{"app":"MatTransform","format":"1"}""", "Rule.BackupForeign")]
    [InlineData("""{"app":"MatTransform","format":2,"new":true}""", "Rule.BackupNewer")]
    [InlineData("""{"app":"MatTransform","format":1}""", "Rule.BackupDamaged")]
    public void What_is_no_backup_is_told_apart_from_a_damaged_one(string text, string key) => Assert.Equal(key, Refused(Encoding.UTF8.GetBytes(text)).Key);

    [Fact]
    public void A_file_that_is_too_large_is_not_read()
    {
        using var huge = new Huge();
        Assert.Equal("Rule.BackupTooLarge", Assert.Throws<RuleException>(() => BackupReader.Read(huge, DateTime.UtcNow)).Key);
    }

    /// <summary>The fingerprint of each of these is right. Somebody has written them by hand.</summary>
    [Fact]
    public void What_could_not_be_set_up_here_is_refused()
    {
        var (target, profile) = (Whole.Targets[0], Whole.Profiles[0]);
        var text = Encoding.UTF8.GetString(Backups.Write(Whole));
        var body = text[..text.LastIndexOf(",\"sha256\"", StringComparison.Ordinal)];
        Refused(Signed(body.Replace("\"rules\":[", "\"rules\":[null,", StringComparison.Ordinal)));
        Refused(Signed(body.Replace("\"kind\":", "\"unknown\":1,\"kind\":", StringComparison.Ordinal)));
        Refused(Signed(body.Replace("\"kind\":", "\"kind\":\"Backup\",\"kind\":", StringComparison.Ordinal)));
        Refused(Signed(body + "}"));
        BackupContent[] all =
        [
            Whole with { Targets = [target, target] },
            Whole with { Targets = [target, target with { Key = "other", Outputs = [] }] }, // the same name twice
            Whole with { Targets = [target with { Key = "../../etc" }] },
            Whole with { Targets = [target with { Name = new string('x', Limits.Name + 1) }] },
            Whole with { Targets = [target with { Name = " " }] },
            Whole with { Targets = [target with { Words = new WordList([new WordRow("a", new WordEntry("EK", "price")), new WordRow("b", new WordEntry("ek", "sku"))]) }] },
            Whole with { Targets = [target with { Words = new WordList([new WordRow("a", new WordEntry("EK", "../price"))]) }] }, // it points to nothing that could be a field
            Whole with { Targets = [target with { Outputs = [target.Outputs[0], target.Outputs[0]] }] },
            Whole with { Rules = [Whole.Rules[0], Whole.Rules[0]] },
            Whole with { Rules = [Whole.Rules[0] with { Stage = RuleStage.Result, Target = "nobody" }] },
            Whole with { Profiles = [profile, profile] },

            Whole with { Settings = new BackupSettings(7) },
        ];
        foreach (var (at, content) in all.Index())
        {
            var file = Backups.Write(content);
            var error = Record.Exception(() => Backups.Read(file));
            Assert.True(error is RuleException { Key: "Rule.BackupDamaged" }, $"{at}: {error?.Message ?? "taken"}");
        }
    }

    /// <summary>What is wrong with a profile belongs to that profile, so that a backup can go on without it.</summary>
    [Fact]
    public void A_damaged_profile_is_named()
    {
        var profile = Whole.Profiles[0];
        var version = profile.Versions[0];
        BackupProfile[] all =
        [
            profile with { Versions = [] },
            profile with { Versions = [profile.Versions[1], profile.Versions[0]] },
            profile with { Versions = [version with { Content = version.Content with { Target = "nobody" } }] },
            profile with { Versions = [.. Enumerable.Range(1, Limits.VersionsInABackup + 1).Select(number => version with { Number = number })] },
            profile with { Versions = [version with { Number = int.MaxValue }] },
            profile with { Versions = [version with { Date = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc) }] },
            profile with { Versions = [version with { Date = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc) }] },
        ];
        foreach (var (at, damaged) in all.Index())
        {
            var error = Refused(Backups.Write(Whole with { Profiles = [damaged, profile with { Key = "good", Name = "Pellin" }] }));
            Assert.Equal((at, "Rule.BackupProfile", "Falkner"), (at, error.Key, Assert.Single(error.Values)));
        }

        foreach (var at in new[] { DateTime.MinValue, DateTime.MaxValue, new DateTime(2027, 1, 14, 2, 0, 0, DateTimeKind.Local) })
        {
            Assert.Equal("Rule.BackupDamaged", Refused(Backups.Write(Whole with { Created = at.Kind == DateTimeKind.Local ? DateTime.SpecifyKind(at, DateTimeKind.Unspecified) : DateTime.SpecifyKind(at, DateTimeKind.Utc) })).Key);
        }
    }

    [Fact]
    public void One_profile_takes_along_what_it_needs_and_nothing_of_the_others()
    {
        var own = new BackupProfile("own", "Falkner", [new BackupVersion(1, ContentOf(new SavedSteps("inner")), VersionTitle.First, Now), new BackupVersion(4, ContentOf(new SavedSteps("outer")), VersionTitle.CopyOf("Pellin"), Now)], ["sku"], "falkner");
        var other = new BackupProfile("other", "Pellin", [new BackupVersion(1, ContentOf(new SavedSteps("secret")), VersionTitle.First, Now)], ["Pellin Nr."]);
        var target = Whole.Targets[0] with
        {
            Words = new WordList([new WordRow("a", new WordEntry("Price", "price")), new WordRow("d", new WordEntry("Pellin EK", "price")), new WordRow("b", new WordEntry("Falkner Preis", "price"), "Falkner"), new WordRow("c", new WordEntry("Pellin Preis", "price"), "Pellin")]),
            Fields = Whole.Targets[0].Fields with { Gone = [new GoneField("old", "Pellin Nr.")] },
            Outputs = [Whole.Targets[0].Outputs[0], Whole.Targets[0].Outputs[1] with { Name = "Pellin only" }],
        };
        BackupRule[] rules =
        [
            new("inner", "Inner", RuleStage.Field, new RuleContent([new TidySpaces()]), TestValues: "Pellin 12"), new("outer", "Outer", RuleStage.Field, new RuleContent([new DigitsOnly()]), TestValues: "Pellin 13"),
            new("secret", "Of Pellin", RuleStage.Field, new RuleContent([new RemoveText("Pellin")])), new("elsewhere", "Of Pellin too", RuleStage.Result, new RuleContent(Row: Whole.Rules.First(rule => rule.Content.Row is not null).Content.Row), "second"),
        ];
        var all = new BackupContent(BackupKind.Backup, Now, [target, Whole.Targets[0] with { Key = "second", Name = "Second", Outputs = [] }], rules, [own, other], new BackupSettings(50));
        var file = ProfileFile.Of(all, own);
        Assert.Equal(BackupKind.Profile, file.Kind);
        Assert.DoesNotContain("Pellin", Backups.Text(file), StringComparison.Ordinal);
        Assert.Equal((1, 1, 2, 1), (file.Targets.Count, file.Targets[0].Outputs.Count, file.Targets[0].Words.Rows.Count, file.Profiles.Count));
        Assert.Equal(["Price", "Falkner Preis"], file.Targets[0].Words.Rows.Select(row => row.Word!.Word)); // typed by hand and used by a column of it, or learned from its lists
        Assert.Equal(["outer"], file.Rules.Select(rule => rule.Key));
        Assert.Equal([4], file.Profiles[0].Versions.Select(version => version.Number));
        Assert.Null(file.Settings);
        Assert.Equal(Backups.Text(file), Backups.Text(Backups.Read(Backups.Write(file)))); // the same reader takes it

        ProfileContent ContentOf(Step step) => new(new Profile { Fields = [new FieldMapping("price", "price") { Steps = [step] }], ResultRules = [new SavedRowRule("elsewhere")] }, Whole.Targets[0].Key, [Whole.Targets[0].Outputs[0].Key]);
    }

    private static DateTime Now => new(2027, 1, 14, 2, 0, 0, DateTimeKind.Utc);

    /// <summary>200 places, spread over all of it, with the first and the last one.</summary>
    private static IEnumerable<int> Places(int length) => Enumerable.Range(0, 200).Select(i => (int)((long)i * (length - 1) / 199));

    private static RuleException Refused(byte[] file) => Assert.Throws<RuleException>(() => Backups.Read(file));

    private static byte[] Signed(string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        return [.. bytes, .. Encoding.ASCII.GetBytes($",\"sha256\":\"{Convert.ToHexStringLower(SHA256.HashData(bytes))}\"}}")];
    }

    /// <summary>Everything that can be written down, in one target with one profile.</summary>
    private static BackupContent Content()
    {
        string[] names = ["sku", "price", "k7f3m2q9"];
        var fields = new FieldList([.. names.Select(name => new FieldRow(new TargetField(name, "Field " + name, name, name == "price" ? FieldType.Money : FieldType.Text), FieldGroup.Article))]) { Gone = [new GoneField("old", "Old")] };
        var outputs = Examples.Formats.Index().Select(one => new BackupOutput("o" + one.Index, "File " + one.Index, new Output("File " + one.Index, one.Item) { Fields = names, FileName = "{lieferant}" }, "What it is for")).ToList();
        var target = new BackupTarget("shop", "Webshop", "articles", fields, new WordList([new WordRow("w1", new WordEntry("EK netto", "price"), "Falkner"), new WordRow(WordList.SameName, new SameNameEntry())]), outputs, "For the shop");
        BackupRule[] rules =
        [
            new("k7f3m2q9", "Steps", RuleStage.Field, new RuleContent([.. Examples.Steps.Where(step => step is not (AppendColumn or WhenEmptyColumn) && StepCatalog.Allows(RuleStage.Field, step))]), Description: "All of them", TestValues: "12,50\n„x“"),
            .. Examples.Rules.Where(rule => rule is not SavedRowRule && RowCatalog.Find(rule.GetType().Name, RuleStage.Rows) is not null).Index().Select(one => new BackupRule("r" + one.Index, "Row " + one.Index, RuleStage.Rows, new RuleContent(Row: one.Item))),
        ];
        var profile = new Profile { Fields = [new FieldMapping("sku", "Nr") { Steps = [.. Examples.Steps] }, new FieldMapping("price", "EK „netto“\t")], RowRules = [.. Examples.Rules] };
        var content = new ProfileContent(profile, "shop", ["o0", "o1"], AlwaysAsk: true) { Touched = ["sku"], KnownLists = ["Preise"] };
        return new BackupContent(BackupKind.Backup, Now, [target], rules,
            [new BackupProfile("falkner", "Falkner", [new BackupVersion(3, content, VersionTitle.First, Now), new BackupVersion(5, content with { AlwaysAsk = false }, VersionTitle.FromBackup(new DateOnly(2027, 1, 2)), Now)], ["Nr", "EK „netto“\t"], "falkner", "Every month")],
            new BackupSettings(100));
    }

    private sealed class Huge : MemoryStream
    {
        public override long Length => Limits.Backup + 1;
    }
}
