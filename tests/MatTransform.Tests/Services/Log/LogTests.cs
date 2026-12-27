using System.Text;
using MatTransform.Core;
using MatTransform.Core.Accounts;
using MatTransform.Core.Common;
using MatTransform.Core.Documents;
using MatTransform.Core.Log;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Data;
using MatTransform.Infrastructure.Log;
using MatTransform.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatTransform.Tests.Services.Log;

[Collection(DatabaseCollection.Name)]
public sealed class LogTests(TestApp app) : IClassFixture<TestApp>, IAsyncLifetime
{
    private Person _admin = null!;

    public async Task InitializeAsync()
    {
        if (TestDatabases.Missing is null)
        {
            await app.WithDbAsync(db => db.Log.ExecuteDeleteAsync());
            _admin = await app.AddPersonAsync("Reader" + Guid.NewGuid().ToString("N")[..6], AppRole.Administrator);
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [DbFact]
    public async Task Everybody_reads_the_same_line_in_the_own_language()
    {
        await WriteAsync(log => log.Add(LogAction.RoleChanged, Severity.Info, _admin, "Ada", "Checker"));
        await WriteAsync(log => log.Add(LogAction.MailFailed, Severity.Error, null, "ada@example.com", "SignIn"));
        Assert.Equal(
            ["Mail an ada@example.com ging nicht raus. Benutzer oder Passwort stimmen nicht.", "Neue Rolle für Ada: Prüfer"], (await ListAsync()).Rows.Select(line => line.Text));
        var english = await app.WithAsync(sp => sp.GetRequiredService<LogService>().ListAsync(_admin with { Language = Languages.English }, LogFilter.People, 1));
        Assert.Equal(("New role for Ada: Checker", _admin.Name, _admin.Email), Assert.Single(english.Rows) is var line ? (line.Text, line.Who, line.Email) : default);
    }

    [DbFact]
    public async Task Problems_and_what_people_have_done_can_be_seen_alone()
    {
        await WriteAsync(log => log.Add(LogAction.MailDisconnected, Severity.Info, _admin));
        await WriteAsync(log => log.Add(LogAction.PasswordLocked, Severity.Warning, null, "ada@example.com"));
        await WriteAsync(log => log.Add(LogAction.MailFailed, Severity.Error, null, "ada@example.com", "Server"));
        Assert.Equal(3, (await ListAsync()).Total);
        Assert.Equal([Severity.Error, Severity.Warning], (await ListAsync(LogFilter.Problems)).Rows.Select(line => line.Level));
        Assert.Equal([_admin.Name], (await ListAsync(LogFilter.People)).Rows.Select(line => line.Who));
    }

    [DbFact]
    public async Task A_long_log_comes_in_pages_of_a_hundred_and_a_wrong_page_is_the_last_one()
    {
        await WriteAsync(log =>
        {
            for (var i = 1; i <= 205; i++)
            {
                log.Add(LogAction.PersonDeleted, Severity.Info, _admin, "Person " + i);
            }
        });
        Assert.Equal((100, 205, "Person 205 entfernt"), await ListAsync() is var first ? (first.Rows.Count, first.Total, first.Rows[0].Text) : default);
        Assert.Equal((5, 3, "Person 1 entfernt"), await ListAsync(page: 99) is var last ? (last.Rows.Count, last.Page, last.Rows[^1].Text) : default);
        Assert.Equal(1, (await ListAsync(page: -3)).Page);
    }

    [DbFact]
    public async Task A_line_is_only_there_when_the_change_is()
    {
        await app.WithAsync(async sp =>
        {
            await using (await sp.GetRequiredService<AppDbContext>().Database.BeginTransactionAsync())
            {
                sp.GetRequiredService<LogWriter>().Add(LogAction.MailDisconnected, Severity.Info, _admin);
                await sp.GetRequiredService<AppDbContext>().SaveChangesAsync();
            }
        });
        Assert.Empty(await app.LogAsync());
    }

    [DbFact]
    public async Task The_file_holds_the_filtered_lines_for_a_spreadsheet_and_runs_no_formula()
    {
        await WriteAsync(log => log.Add(LogAction.PersonEnabled, Severity.Info, _admin, "Ada; \"die Erste\""));
        await WriteAsync(log => log.Add(LogAction.PersonDeleted, Severity.Info, _admin with { Name = "=1+1" }, "=cmd|'/c calc'!A1"));
        await WriteAsync(log => log.Add(LogAction.PasswordLocked, Severity.Warning, null, "ada@example.com"));

        var bytes = await FileAsync(_admin, LogFilter.All);
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n");
        Assert.Equal(("Zeit;Art;Was;Wer;E-Mail", 5, ""), (lines[0], lines.Length, lines[^1]));
        Assert.EndsWith(";Warnung;Zu viele falsche Passwörter: ada@example.com;MatTransform;", lines[1], StringComparison.Ordinal);
        Assert.EndsWith($";Info;'=cmd|'/c calc'!A1 entfernt;'=1+1;{_admin.Email}", lines[2], StringComparison.Ordinal);
        Assert.EndsWith($";Info;\"Ada; \"\"die Erste\"\" entsperrt\";{_admin.Name};{_admin.Email}", lines[3], StringComparison.Ordinal);

        var english = Encoding.UTF8.GetString(await FileAsync(_admin with { Language = Languages.English }, LogFilter.Problems));
        Assert.Contains("Time,Kind,What,Who,E-mail", english, StringComparison.Ordinal);
        Assert.Equal(3, english.Split("\r\n").Length);
    }

    [Theory] // what a spreadsheet would run gets a sign in front, everything else stays as it is
    [InlineData("=1+1", "'=1+1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("+cmd", "'+cmd")]
    [InlineData("-A1", "'-A1")]
    [InlineData("\t=1", "'\t=1")]
    [InlineData("-12,50", "-12,50")]
    [InlineData("+49 30 123456", "+49 30 123456")]
    [InlineData("a=b", "a=b")]
    public void A_cell_is_guarded_only_when_it_could_be_a_formula(string text, string cell) => Assert.Equal(cell, SpreadsheetCell.Write(text, ';'));

    [DbFact]
    public async Task Only_administrators_read_it()
    {
        var editor = await app.AddPersonAsync("Curious", AppRole.Editor);
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<LogService>().ListAsync(editor, LogFilter.All, 1)));
        await Assert.ThrowsAsync<ForbiddenException>(() => FileAsync(editor, LogFilter.All));
    }

    private Task<PageOf<LogLine>> ListAsync(LogFilter filter = LogFilter.All, int page = 1) => app.WithAsync(sp => sp.GetRequiredService<LogService>().ListAsync(_admin, filter, page));

    private Task<byte[]> FileAsync(Person actor, LogFilter filter) => app.WithAsync(async sp =>
    {
        using var file = new MemoryStream();
        await sp.GetRequiredService<LogService>().WriteCsvAsync(actor, filter, TimeZoneInfo.Utc, file);
        return file.ToArray();
    });

    private Task WriteAsync(Action<LogWriter> write) => app.WithAsync(async sp =>
    {
        write(sp.GetRequiredService<LogWriter>());
        await sp.GetRequiredService<AppDbContext>().SaveChangesAsync();
    });
}
