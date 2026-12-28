using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LimitsViewTests
{
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly Account Work = new() { Provider = Provider.ChatGpt, Name = "work", DataDir = @"C:\data\work" };

    /// A week in each window: 40 percent for 4 dollars, evenly on 20 hours of its days. The last one has 10 percent so far.
    private static (List<LimitReading> Read, List<TokenUse> Uses) Weeks(int weeks, string who)
    {
        var (read, uses) = (new List<LimitReading>(), new List<TokenUse>());
        for (var week = -weeks; week <= 0; week++)
        {
            var start = Now.AddDays(week * 7 - 2);
            for (var hour = 0; hour <= (week == 0 ? 10 : 166); hour++)
            {
                if (hour is > 0 and <= 40) uses.Add(new(start.AddHours(hour).AddMinutes(-20), "gpt-6-sol", hour % 4 == 0 ? @"C:\work\site" : @"C:\work\shop", $"s{week}", 0, 0, 0, 0, 5_000));
                read.Add(new(start.AddHours(hour), "Weekly", 100 - Math.Min(hour, 40), start.AddDays(7), null, who));
            }
        }
        return (read, uses);
    }

    private static LimitAnswer Of(LimitCase its) => LimitAnswer.Of(its, its.Look(new(new()), Now));

    private static LimitCase Made(Account account, int weeks, bool counts = true)
    {
        var (read, uses) = Weeks(weeks, Figures.Mark(account, "one")!);
        // Somebody else had the entry before.
        read.InsertRange(0, [new(Now.AddDays(-200), "Weekly", 1, Now.AddDays(-199), null, "other"), new(Now.AddDays(-198), "Weekly", 100, Now.AddDays(-190), null, "other")]);
        List<Limit> limits = [new("Weekly", 90, Now.AddDays(5), TimeSpan.FromDays(7)), new("Code review", 50, Now.AddDays(5), TimeSpan.FromDays(7), Extra: true)];
        return new(account, limits[0], Now.AddHours(-1), limits, [new(account, null, Figures.Mark(account, "one"), null, null, read) { Count = counts ? new(uses, DateTimeOffset.MinValue) : null }], [], true);
    }

    [Fact]
    public void The_answer_has_who_used_it_what_one_percent_buys_and_how_full_it_was()
    {
        var its = Of(Made(Work, 6));
        Assert.Empty(its.Notes);
        Assert.Equal(("chatgpt", "work", "Weekly", 10.0, Now.AddDays(-2)), (its.App, its.Name, its.Limit, its.UsedPercent, its.Since));
        Assert.Equal([(@"C:\work\shop", 0.8), (@"C:\work\site", 0.2)], its.Counted!.Projects.Select(p => (p.Project, p.Share)));
        Assert.Equal(("price", 50_000L, "s0"), (its.Counted.SharesOf, its.Counted.Tokens, Assert.Single(its.Counted.Conversations).Id));
        Assert.Equal((5_000L, 5_000L, 5_000L, 7), (its.OnePercent!.Tokens, its.OnePercent.TokensFrom, its.OnePercent.TokensTo, its.OnePercent.Windows));
        Assert.Null(its.OnePercent.Change);
        Assert.Equal((0, 40.0, 40.0, 6), (its.EarlierWindows.UsedUp, its.EarlierWindows.HalfUsedAtLeastPercent, its.EarlierWindows.FullestPercent, its.EarlierWindows.Windows.Count));
        var json = JsonSerializer.Serialize(its);
        Assert.DoesNotContain("example.com", json);
        Assert.DoesNotContain(Figures.Mark(Work, "one")!, json);

        var lines = its.Lines(new()).ToList();
        Assert.StartsWith("ChatGPT (work), Weekly: 10% used, read ", lines[0]);
        Assert.Contains(@"     80%  C:\work\shop", lines);
        Assert.Contains(lines, l => l.StartsWith("  One percent: about 5,000 tokens, mostly 5,000 to 5,000, or $0.05, mostly $0.05 to $0.05. An estimate from 7 windows since "));
        Assert.Contains("  Earlier windows: 0 of 6 used up. In at least half of them, 40% or more was used, and 40% in the fullest. Windows without use aren't counted.", lines);
        // Less than a cent isn't nothing.
        its = its with { OnePercent = its.OnePercent with { CostUsd = 0.004, CostUsdFrom = 0.003, CostUsdTo = 0.005 } };
        Assert.Contains(its.Lines(new()), l => l.StartsWith("  One percent: about 5,000 tokens, mostly 5,000 to 5,000, or <$0.01. An estimate from 7 windows since "));
    }

    [Fact]
    public void Without_counts_or_enough_windows_it_says_why_there_is_no_estimate()
    {
        var its = Of(Made(Work, 6, counts: false));
        Assert.Equal((null, null, "Tokens aren't counted, or some couldn't be.", 6), (its.Counted, its.OnePercent, its.Why, its.EarlierWindows.Windows.Count));
        its = Of(Made(Work, 2));
        Assert.Contains("  One percent: not known. It takes 5 windows with at least 10% used here while OmniGraft ran, and there are 3.", its.Lines(new()));
        var made = Made(Work, 6);
        its = Of(made with { With = [made.With[0] with { History = [.. made.With[0].History.Select(r => r with { Plan = r.At < Now.AddDays(-9) ? "Plus" : "Pro" })] }] });
        Assert.Contains("  One percent: not known. The plan changed. It takes 5 windows since then with at least 10% used here while OmniGraft ran, and there are 2.", its.Lines(new()));
    }

    [Fact]
    public void A_change_and_an_early_reset_have_their_figures_in_words_and_in_json()
    {
        var made = Made(Work, 11);
        LimitReading Named(LimitReading r) => r with { Plan = "Pro" };
        // One percent bought twice as much until five weeks ago.
        var twice = made.With[0].Count!.Uses.Select(u => u.At < Now.AddDays(-37) ? u with { Output = 10_000 } : u).ToList();
        // The week before last was given back on its third day.
        var history = made.With[0].History.Select(Named).Select(r => r.At > Now.AddDays(-13) && r.At < Now.AddDays(-9) ? r with { Left = 100, Resets = Now.AddDays(-2) } : r).ToList();
        var its = Of(made with { With = [made.With[0] with { History = history, Count = new(twice, DateTimeOffset.MinValue) }] });
        var early = Assert.Single(its.EarlyResets);
        Assert.Equal((Now.AddDays(-9), 60.0, true), (early.Due, early.PercentLeftBefore, early.MayBeSavedReset));
        Assert.Contains(its.Lines(new()), l => l.StartsWith("  Early resets: 1. The last one was seen ") && l.EndsWith(". Using a saved reset would look the same."));
        var step = its.OnePercent!.Change!;
        Assert.Equal((0.5, 0.1, 0.05, true), (step.Times, step.CostUsdBefore, step.CostUsdSince, step.IsSamePlan));
        Assert.Contains(its.Lines(new()), l => l.Contains($"0.5 times as much as before: $0.05 by API price in {step.WindowsSince} windows, and $0.10 in the {step.WindowsBefore} before. The service may have changed, but steady use elsewhere would look the same."));
        // Without the plan, it can have been that.
        its = Of(made with { With = [made.With[0] with { Count = new(twice, DateTimeOffset.MinValue) }] });
        Assert.Empty(its.EarlyResets);
        Assert.Contains(its.Lines(new()), l => l.Contains("The service or the plan may have changed"));
        Assert.DoesNotContain(its.Lines(new()), l => l.Contains("Early resets"));
    }

    [Fact]
    public void What_is_only_known_as_at_least_so_much_says_so_in_words_and_in_json()
    {
        var made = Made(Work, 1);
        var count = made.With[0].Count!;
        LimitCase With(TokenCount its) => made with { With = [made.With[0] with { Count = its }] };
        var low = Of(With(count with { Uses = [.. count.Uses.Select(u => u with { IsLow = u.Project == @"C:\work\site" })] }));
        Assert.Equal([(@"C:\work\shop", false), (@"C:\work\site", true)], low.Counted!.Projects.Select(p => (p.Project, p.IsAtLeast)));
        Assert.Contains("\"IsAtLeast\":true", JsonSerializer.Serialize(low.Counted));
        Assert.Contains(low.Lines(new()), l => l.EndsWith(": 50,000+ tokens, $0.50+ by API price"));
        Assert.Contains("  The app marked some counts as too low, so it is at least that much.", low.Lines(new()));
        // It was used, and nothing was saved of that. That isn't nothing.
        var silent = Of(With(new([], default) { LastUse = Now.AddDays(-1) }));
        Assert.Null(silent.Counted);
        Assert.Equal("It was used since the last reset, but the app saved no counts of that.", Assert.Single(silent.Notes));
        Assert.DoesNotContain(silent.Lines(new()), l => l.Contains("0 tokens"));
        Assert.Contains("Some chats may be missing, because the app had deleted them before they were counted.", Of(With(count with { Whole = Now.AddDays(-1) })).Notes);
        var some = Of(made with { Limit = made.Limit with { Covers = "Fable" } });
        Assert.Contains("The limit is only for Fable, and other models are counted here too.", some.Notes);
        // Somebody else had it for a part of the week.
        var read = made.With[0].History.Select(r => r.At > Now.AddDays(-2) && r.At < Now.AddDays(-2).AddHours(5) ? r with { Who = "other" } : r).ToList();
        var left = Of(made with { With = [made.With[0] with { History = read }] });
        Assert.Contains("15,000 tokens are left out, as they were used with another sign-in.", left.Notes);
        Assert.Contains("Somebody else may have been signed in for a part of it.", left.Notes);
    }

    [Fact]
    public void A_limit_that_has_reset_and_very_full_or_small_parts_are_told_as_they_are()
    {
        var made = Made(Work, 1);
        var ended = Of(made with { Limit = made.Limit with { Resets = Now.AddMinutes(-5) } });
        Assert.Equal((null, true, null, null), (ended.UsedPercent, ended.HasReset, ended.Since, ended.Counted));
        Assert.StartsWith("ChatGPT (work), Weekly: has reset, read ", ended.Lines(new()).First());
        Assert.Contains("  It has reset since it was read. 'omnigraft usage' reads it anew.", ended.Lines(new()));
        Assert.StartsWith("ChatGPT (work), Weekly: >99% used", Of(made with { Limit = made.Limit with { Remaining = 0.4 } }).Lines(new()).First());
        Assert.StartsWith("ChatGPT (work), Weekly: 100% used", Of(made with { Limit = made.Limit with { Remaining = 0 } }).Lines(new()).First());
        // Five large projects and one that is next to nothing.
        var uses = Enumerable.Range(0, 6).Select(i => new TokenUse(Now.AddDays(-1), "gpt-6-sol", $"p{i}", "s", 0, 0, 0, 0, i == 5 ? 100 : 100_000)).ToList();
        Assert.Contains("     <1%  others", Of(made with { With = [made.With[0] with { Count = new(uses, default) }] }).Lines(new()));
        var off = Of(made with { IsKept = false, With = [made.With[0] with { History = [] }] });
        Assert.StartsWith("No history of limits is kept now.", off.Why);
        Assert.Contains("  Earlier windows: none known.", off.Lines(new()));
        // The setting is named once, also when something else stands in the way of an estimate.
        const string Off = "  Earlier windows: none known. No history of limits is kept now. 'omnigraft settings history on' turns it on.";
        var kimi = new Account { Provider = Provider.Kimi, Name = "work", HomeDir = Work.HomeDir };
        foreach (var other in new[] { Of(Made(kimi, 1) with { IsKept = false, With = [made.With[0] with { Account = kimi, History = [] }] }), Of(made with { IsKept = false, With = [made.With[0] with { Count = null, Gap = NoWorth.CountingOff, History = [] }] }) })
            Assert.Contains(Off, other.Lines(new()));
        Assert.DoesNotContain("IsKept", System.Text.Json.JsonSerializer.Serialize(off));
        // Used at another entry, and nobody knows by whom. That isn't nothing.
        var beside = Of(made with { With = [made.With[0] with { Count = new([], default) }], Beside = [made.With[0] with { Account = Work with { Name = "laptop", DataDir = @"C:\data\laptop" }, History = [] }] });
        Assert.Equal((0L, "Some chats of another entry or an added folder may have used this limit too. They aren't counted here."), (beside.Counted!.Tokens, Assert.Single(beside.Notes)));
    }

    private static IEnumerable<System.Text.Json.Nodes.JsonObject> Entries(System.Text.Json.Nodes.JsonNode? node) => node switch
    {
        System.Text.Json.Nodes.JsonObject its => its.ContainsKey("Name") ? [its] : its.SelectMany(p => Entries(p.Value)),
        System.Text.Json.Nodes.JsonArray all => all.SelectMany(Entries),
        _ => [],
    };

    [Fact]
    public void Only_what_was_read_of_whoever_is_signed_in_is_shown_and_nothing_is_asked()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var store = new AccountStore(root);
            var account = store.Add(Provider.Antigravity, "work");
            var unread = new List<Account>();
            List<LimitAnswer> Answers() { unread.Clear(); return LimitsView.Answers(store, [account], unread.Add); }
            Assert.Empty(Answers());
            Assert.Equal(account, Assert.Single(unread));
            Assert.Empty(LimitsView.Lines([], new()));

            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(account.HomeDir!, ".gemini")).FullName, "oauth-token.json"), """{"id_token_email":"a@example.com"}""");
            LastReading.Save(account, SignIn.Read(account), new([new("Weekly", 90, DateTimeOffset.UtcNow.AddDays(3), TimeSpan.FromDays(7))]), null, new(root));
            var its = Assert.Single(Answers());
            Assert.Empty(unread);
            Assert.Equal(("Weekly", 10.0, 0L), (its.Limit, its.UsedPercent, its.Counted!.Tokens));
            var lines = LimitsView.Lines([its], new()).ToList();
            Assert.Contains("  Earlier windows: none known yet.", lines);
            Assert.StartsWith("Shares are of what was counted on this PC", lines[^1]);

            // An entry whose folder can't be found has its last count, and what it used since is missing.
            var file = Path.Combine(root, "accounts.json");
            var saved = File.ReadAllText(file);
            var gone = store.Add(Provider.Antigravity, "linux");
            var list = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
            foreach (var one in Entries(list).Where(e => (string?)e["Name"] == "linux")) one["LimitsOnly"] = true;
            File.WriteAllText(file, list.ToJsonString());
            Files.DeleteTree(gone.HomeDir!);
            its = Assert.Single(Answers());
            Assert.Equal("Tokens aren't counted, or some couldn't be.", its.Why);
            Assert.Contains("Some chats couldn't be counted.", its.Notes);
            File.WriteAllText(file, saved);

            TokenChoices.Change(root, c => c with { Off = true });
            its = Assert.Single(Answers());
            Assert.Equal((null, TokenLog.IsOff, TokenLog.IsOff), (its.Counted, its.Why, Assert.Single(its.Notes)));
            TokenChoices.Change(root, c => c with { Off = false });
            // Without a limit in it, a reading is none.
            LastReading.Save(account, SignIn.Read(account), new([]), null, new(root));
            Assert.Empty(Answers());
            Assert.Equal(account, Assert.Single(unread));
        }
        finally { Files.DeleteTree(root); }
    }

    [Fact]
    public void One_account_that_cannot_be_read_costs_only_itself_and_counting_says_how_far_it_is()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var store = new AccountStore(root);
            var (one, two) = (store.Add(Provider.Antigravity, "work"), store.Add(Provider.Antigravity, "studio"));
            foreach (var account in new[] { one, two })
            {
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(account.HomeDir!, ".gemini")).FullName, "oauth-token.json"), $$"""{"id_token_email":"{{account.Name}}@example.com"}""");
                LastReading.Save(account, SignIn.Read(account), new([new("Weekly", 90, DateTimeOffset.UtcNow.AddDays(3), TimeSpan.FromDays(7))]), null, new(root));
            }
            // A folder in its place can't be read as a file.
            Directory.CreateDirectory(new LimitHistory(root).PathOf(one));
            var (failed, counted) = (new List<Account>(), new List<Account>());
            var answers = LimitsView.Answers(store, [one, two], _ => { }, (a, _) => failed.Add(a), a => { counted.Add(a); return new Direct(_ => { }); });
            Assert.Equal(["work", "studio"], answers.Select(a => a.Name));
            Assert.Equal(one, Assert.Single(failed));
            Assert.Equal(("The history of limits couldn't be read.", "The history of limits couldn't be read."), (answers[0].Why, Assert.Single(answers[0].Notes)));
            Assert.Contains("  Earlier windows: couldn't be read.", answers[0].Lines(new()));
            Assert.Equal((0, 1, 0), (LimitsView.Code([one, two], failed), LimitsView.Code([one], failed), LimitsView.Code([], failed)));
            // The usual entry of the app is counted too, as it may have used the limit.
            Assert.Equal((3, Provider.Antigravity), (counted.Count, Assert.Single(counted, a => a.IsDefault).Provider));
            Assert.Equal([one, two], counted.Where(a => !a.IsDefault));
        }
        finally { Files.DeleteTree(root); }
    }
}
