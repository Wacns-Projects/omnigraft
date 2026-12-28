using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ComingResetsTests : IDisposable
{
    // Noon here, so that a few hours more or less are still today wherever the test runs.
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Local));
    private static readonly DateOnly Today = new(2026, 12, 23);
    private static readonly TimeSpan FiveHours = TimeSpan.FromHours(5), Week = TimeSpan.FromDays(7);
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);

    private static Limit Short(double left, double hours = 2) => new("5-hour", left, Now.AddHours(hours), FiveHours);
    private static Limit Weekly(double left, double days = 3) => new("Weekly", left, Now.AddDays(days), Week);

    [Fact]
    public void Only_a_reset_that_a_reading_names_and_that_is_still_to_come_is_known()
    {
        var read = Now.AddHours(-1);
        var coming = ComingResets.Of([Weekly(40), Short(0), new("Monthly", 90, null, TimeSpan.FromDays(30)), new("Old", 5, Now, FiveHours), new("Older", 5, Now.AddHours(-1), FiveHours), new("Nameless", 5, Now.AddDays(9))], read, Now);
        Assert.Equal([("5-hour", ResetKind.Short, 0d), ("Weekly", ResetKind.Long, 40d), ("Nameless", ResetKind.Long, 5d)], coming.Select(c => (c.Name, c.Kind, c.Left!.Value)));
        Assert.All(coming, c => Assert.Equal((read, true), (c.Read!.Value, c.IsLimit)));
        Assert.Equal((Now.AddDays(3), Today.AddDays(3)), (coming[1].Moment, coming[1].Day));
    }

    [Fact]
    public void A_plan_renews_on_the_last_day_of_a_short_month_and_ends_once()
    {
        var plan = new Subscription(Guid.NewGuid(), "Pro", null, Every.Month, new(2026, 10, 31));
        Assert.Equal([new(2026, 12, 31), new(2027, 1, 31), new(2027, 2, 28), new(2027, 3, 31)], ComingResets.Of(plan, Today, new(2027, 4, 1)).Select(r => r.Day));
        Assert.Equal((ResetKind.Renewal, "Pro", plan.Id, false), ComingResets.Next(plan, Today) is { } next ? (next.Kind, next.Name, next.Plan!.Value, next.IsLimit) : default);
        var ending = plan with { Renews = false, Next = Today };
        Assert.Equal((ResetKind.End, Today), ComingResets.Next(ending, Today) is { } end ? (end.Kind, end.Day) : default);
        Assert.Null(ComingResets.Next(ending, Today.AddDays(1)));
    }

    private static List<string> Unfolded(string file) => [.. file.Replace("\r\n ", "").Split("\r\n", StringSplitOptions.RemoveEmptyEntries)];

    [Fact]
    public void A_calendar_file_is_as_the_standard_asks()
    {
        var long_ = string.Concat(Enumerable.Repeat("Ä€😀", 40));
        // Two hours after noon in Berlin's summer, which has to be the same moment in every other zone.
        var file = CalendarFile.Write([
            new("a@omnigraft", @"Me, you; a\b" + "\r\nBEGIN:VALARM\u0007", long_, new(2027, 7, 1), new(2027, 7, 1, 14, 0, 0, TimeSpan.FromHours(2))),
            new("b@omnigraft", "Pro renews", "", new(2027, 2, 28)),
            new("a@omnigraft", "Twice", "", new(2027, 7, 1))], new(2026, 12, 23, 11, 0, 5, TimeSpan.Zero));

        Assert.DoesNotContain("\n", file.Replace("\r\n", ""));
        Assert.EndsWith("END:VCALENDAR\r\n", file);
        Assert.All(file.Split("\r\n"), l => Assert.InRange(Encoding.UTF8.GetByteCount(l), 0, 75));
        // Cut between two characters and never inside one.
        Assert.DoesNotContain('\uFFFD', Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(file)));
        var lines = Unfolded(file);
        Assert.Equal(["BEGIN:VCALENDAR", "VERSION:2.0"], lines[..2]);
        Assert.Equal(2, lines.Count(l => l == "BEGIN:VEVENT"));
        Assert.Contains(@"SUMMARY:Me\, you\; a\\b\nBEGIN:VALARM", lines);
        Assert.Contains("DESCRIPTION:" + long_, lines);
        Assert.Contains("DTSTART:20270701T120000Z", lines);
        Assert.Contains("DTSTART;VALUE=DATE:20270228", lines);
        Assert.Contains("DTSTAMP:20261223T110005Z", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("DTEND") || l.StartsWith("RRULE") || l.Contains("TZID"));
    }

    [Fact]
    public void A_later_file_changes_the_entries_of_an_earlier_one()
    {
        static int Number(string file) => int.Parse(Regex.Match(file, @"SEQUENCE:(\d+)").Groups[1].Value);
        CalendarEntry Entry(string name) => new(CalendarFile.IdOf("secret", "c:/made-up", "Weekly"), name, "", Today, Now);
        var (before, after) = (CalendarFile.Write([Entry("work")], Now), CalendarFile.Write([Entry("other") with { At = Now.AddDays(7) }], Now.AddDays(7)));
        Assert.Equal(Unfolded(before).Single(l => l.StartsWith("UID:")), Unfolded(after).Single(l => l.StartsWith("UID:")));
        Assert.True(Number(after) > Number(before) && Number(before) > 0);

        var id = CalendarFile.IdOf("secret", "c:/made-up", "Weekly");
        Assert.DoesNotContain("made-up", id);
        Assert.Equal(4, new[] { id, CalendarFile.IdOf("other", "c:/made-up", "Weekly"), CalendarFile.IdOf("secret", "c:/made-up", "5-hour"), CalendarFile.IdOf("secret", "c:/made-", "upWeekly") }.Distinct().Count());
    }

    private Account Added(string name, params Limit[] limits)
    {
        var account = new AccountStore(root).Add(Provider.Antigravity, name);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(account.HomeDir!, ".gemini")).FullName, "oauth-token.json"), $"made-up {name}");
        if (limits.Length > 0) Save(account, limits);
        return account;
    }

    private void Save(Account account, params Limit[] limits)
    {
        var figures = new LastFigures(root);
        figures.Save(new Dictionary<string, Figures>(figures.Load()) { [Figures.KeyOf(account)] = new(Now.AddMinutes(-20), account.Created, limits) });
    }

    [Fact]
    public void The_command_tells_what_is_saved_and_invents_nothing()
    {
        var (work, late, fresh) = (Added("work", Short(0), Weekly(40.9)), Added("late", Short(10, -1)), Added("fresh"));
        var paused = Added("paused", Weekly(90)) with { Paused = true };
        var kimi = new AccountStore(root).Add(Provider.Kimi, "moon");
        var all = AccountResets.Look(root, [work, late, fresh, paused, kimi], Now);
        Assert.Equal([2, 0, 0, 0, 0], all.Select(a => a.Coming.Count));
        Assert.Equal([true, false, false, false, false], all.Select(a => a.Problem is null));
        Assert.Equal("Reset since the last reading.", all[1].Problem);

        Subscription Plan(string name, DateOnly day, Account? whose) => new(Guid.NewGuid(), name, null, Every.Month, day) { Account = whose is null ? null : new(Figures.KeyOf(whose), whose.Created) };
        List<Subscription> plans = [Plan("Moon", new(2027, 1, 5), kimi), Plan("Loose", Today, null), Plan("Gone", new(2026, 1, 1), null) with { Renews = false }];
        var rows = ResetsView.Rows(all, plans, isWhole: true, Today);
        Assert.Equal(["Loose", "5-hour", "Weekly", "Moon"], rows.Select(r => r.What.Name));
        // For one account, a plan of nobody has no place there.
        Assert.Equal(["Moon"], ResetsView.Rows([.. all.Where(a => a.Account == kimi)], plans, isWhole: false, Today).Select(r => r.What.Name));

        var text = ResetsView.Lines(all, rows, a => a.Name, Now).ToList();
        string Line(string with) => Assert.Single(text, l => l.Contains(with));
        Assert.StartsWith("today ", Line("Loose renews"));
        Assert.Matches(@"^14:00 +Antigravity +work +5-hour limit resets +0% +11:40$", Line("5-hour limit"));
        Assert.Matches(@"^Sat 12:00 .* 40% ", Line("Weekly limit"));
        Assert.StartsWith("Tue 5 Jan 2027 ", Line("Moon renews"));
        Assert.Contains("Usage checks are off.", Line("paused:"));
        Assert.Contains("Not read yet.", Line("fresh:"));
        Assert.Contains("Limits can't be read yet.", Line("moon:"));

        var json = JsonSerializer.SerializeToElement(ResetsView.Json(all, rows));
        var limit = json.GetProperty("resets")[1];
        Assert.Equal(("antigravity", "work", "limit", "5-hour", true, 0d), (limit.GetProperty("app").GetString(), limit.GetProperty("name").GetString(), limit.GetProperty("kind").GetString(), limit.GetProperty("what").GetString(), limit.GetProperty("beginsWhenUsed").GetBoolean(), limit.GetProperty("remainingPercent").GetDouble()));
        Assert.Equal(Now.AddHours(2), limit.GetProperty("at").GetDateTimeOffset());
        var renewal = json.GetProperty("resets")[0];
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null, "2026-12-23"), (renewal.GetProperty("at").ValueKind, renewal.GetProperty("app").ValueKind, renewal.GetProperty("day").GetString()));
        Assert.Equal(5, json.GetProperty("accounts").GetArrayLength());
    }

    [Fact]
    public void The_command_says_the_same_of_Grok_and_when_its_figures_get_newer()
    {
        Account Grok(string name, string? email)
        {
            var account = new AccountStore(root).Add(Provider.Grok, name);
            File.WriteAllText(Path.Combine(TokenRecords.Home(account), "auth.json"), JsonSerializer.Serialize(new Dictionary<string, object> { ["https://auth.x.ai/x"] = new { key = "made-up-key", auth_mode = "oidc", email } }));
            return account;
        }
        var (used, over, unused, nobody) = (Grok("used", "you@example.com"), Grok("over", "you@example.com"), Grok("unused", "you@example.com"), Grok("nobody", null));
        var figures = new LastFigures(root);
        Figures Of(Account account, double days) => new(Now.AddHours(-3), account.Created, [Weekly(62, days)]) { Who = Figures.Mark(account, "you@example.com") };
        figures.Save(new Dictionary<string, Figures> { [Figures.KeyOf(used)] = Of(used, 3), [Figures.KeyOf(over)] = Of(over, -1) });
        var all = AccountResets.Look(root, [used, over, unused, nobody], Now);
        Assert.Equal([null, "Reset since the last reading.", "Not read yet.", "No limit is shown for a sign-in without an email address."], all.Select(a => a.Problem));
        Assert.Equal(Now.AddHours(-3), all[0].Read);
        Assert.Contains(ResetsView.Lines(all, ResetsView.Rows(all, [], true, Today), a => a.Name, Now), l => l == "The figures of Grok are of its last use before OmniGraft looked. After you use it again, run 'omnigraft usage'.");
        // The way to newer figures is most wanted where there are none.
        var none = all.Where(a => a.Account == over || a.Account == unused).ToList();
        Assert.Contains(ResetsView.Lines(none, [], a => a.Name, Now), l => l.EndsWith("run 'omnigraft usage' first."));
        Assert.DoesNotContain(ResetsView.Lines([.. all.Where(a => a.Account == nobody)], [], a => a.Name, Now), l => l.Contains("omnigraft usage"));
        var other = AccountResets.Look(root, [Added("work", Weekly(40))], Now);
        Assert.DoesNotContain(ResetsView.Lines(other, ResetsView.Rows(other, [], true, Today), a => a.Name, Now), l => l.Contains("Grok"));
    }

    /// The window leaves out what has reset and notes of which reading it was. The command gives the same reason then.
    [Fact]
    public void The_command_says_what_the_window_left_out_as_it_has_reset()
    {
        var (gone, partly, older) = (Added("gone"), Added("partly"), Added("older"));
        var read = Now.AddDays(-2);
        Limit open = new("Weekly", 40, null, TimeSpan.FromDays(7));
        Figures Of(Account account, DateTimeOffset at, DateTimeOffset over, params Limit[] limits) => new(at, account.Created, limits) { OverOf = over };
        new LastFigures(root).Save(new Dictionary<string, Figures> { [Figures.KeyOf(gone)] = Of(gone, Now, read), [Figures.KeyOf(partly)] = Of(partly, read, read, open), [Figures.KeyOf(older)] = Of(older, Now, read, open) });
        Assert.Equal(["Reset since the last reading.", "Reset since the last reading.", "No time given, as before the first use."], AccountResets.Look(root, [gone, partly, older], Now).Select(a => a.Problem));
    }

    /// Nothing is left of the figures but whose they were.
    [Theory]
    [InlineData(true, "Reset since the last reading.")]
    [InlineData(false, "The last reading is of another sign-in.")]
    public void Whose_the_last_figures_were_is_known_when_all_have_reset(bool isSame, string problem)
    {
        var account = new AccountStore(root).Add(Provider.Grok, "used");
        File.WriteAllText(Path.Combine(TokenRecords.Home(account), "auth.json"), JsonSerializer.Serialize(new Dictionary<string, object> { ["https://auth.x.ai/x"] = new { key = "made-up-key", auth_mode = "oidc", email = isSame ? "a@example.com" : "b@example.com" } }));
        new LastFigures(root).Save(new Dictionary<string, Figures> { [Figures.KeyOf(account)] = new(Now, account.Created, []) { OverOf = Now.AddDays(-2), Who = Figures.Mark(account, "a@example.com") } });
        Assert.Equal(problem, Assert.Single(AccountResets.Look(root, [account], Now)).Problem);
    }

    [Fact]
    public void Limits_are_shown_when_the_list_of_subscriptions_cannot_be_read()
    {
        var all = AccountResets.Look(root, [Added("work", Weekly(40))], Now);
        File.WriteAllText(Path.Combine(root, "subscriptions.json"), "damaged");
        var (plans, problem) = ResetsView.Plans(root);
        var rows = ResetsView.Rows(all, plans, true, Today);
        Assert.Contains(ResetsView.Lines(all, rows, a => a.Name, Now, problem), l => l.StartsWith("Renewals are missing here. ") && l.Contains("can't be read"));
        var json = JsonSerializer.SerializeToElement(ResetsView.Json(all, rows, problem));
        Assert.Equal((1, problem), (json.GetProperty("resets").GetArrayLength(), json.GetProperty("renewalsProblem").GetString()));
        Assert.Equal("No reset is known.", ResetsView.Lines([], [], a => a.Name, Now, problem).First());
    }

    [Fact]
    public void Without_anything_known_the_command_says_so() =>
        Assert.Equal(["No reset or renewal is known."], ResetsView.Lines([], [], a => a.Name, Now));
}
