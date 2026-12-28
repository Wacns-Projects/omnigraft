using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>The one rule about whose tokens and whose readings belong together, which the window and `omnigraft limits` both ask.</summary>
public sealed partial class LimitCaseTests
{
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly PriceTable Prices = new(new());
    private static readonly Account Codex = new() { Provider = Provider.ChatGpt, Name = "work", DataDir = @"C:\data\work" }, Laptop = Codex with { Name = "laptop", DataDir = @"C:\data\laptop" };
    private static readonly Account Usual = Account.Default(Provider.Claude), Extra = new() { Provider = Provider.Claude, Name = "studio", DataDir = @"C:\data\studio" };
    private static readonly ClaudeLogin You = new("you", "1"), Client = new("client", "2"), Command = new(null, "3"), CommandOfYou = new(null, "1");

    /// Whose a reading is, by its marks and by those of whoever is signed in now.
    [Theory]
    [InlineData(Provider.ChatGpt, "A", null, "A", null, Whose.Theirs)]
    [InlineData(Provider.ChatGpt, "A", null, "B", null, Whose.Another)]
    // Signed in with a key, or read before the marks were kept.
    [InlineData(Provider.ChatGpt, null, null, "B", null, Whose.Unknown)]
    [InlineData(Provider.ChatGpt, "A", null, null, null, Whose.Unknown)]
    [InlineData(Provider.Claude, "org", "you", "org", "you", Whose.Theirs)]
    [InlineData(Provider.Claude, "org", "you", "org", "client", Whose.Another)]
    [InlineData(Provider.Claude, "org", "you", "org 2", "you", Whose.Another)]
    [InlineData(Provider.Claude, "org", "you", "org", null, Whose.Unknown)]
    // Claude Code's sign-in names nobody.
    [InlineData(Provider.Claude, null, null, null, null, Whose.Unknown)]
    public void A_reading_is_of_whom_its_marks_say(Provider app, string? who, string? person, string? itsWho, string? itsPerson, Whose whose) =>
        Assert.Equal(whose, new LimitEntry(app == Provider.Claude ? Usual : Codex, null, who, person, null, []).Of(new(Now, "Weekly", 50, null, null, itsWho, itsPerson)));

    /// Weeks of 40 percent in as many hours, for 5,000 tokens each. The last one began two days ago and 10 percent of it is used.
    private static (List<LimitReading> Read, List<TokenUse> Uses) Weeks(int weeks, string? who, string project = @"C:\work\shop", string? source = null, string? person = null, string name = "Weekly", string model = "gpt-6-sol")
    {
        var (read, uses) = (new List<LimitReading>(), new List<TokenUse>());
        for (var week = -weeks; week <= 0; week++)
        {
            var start = Now.AddDays(week * 7 - 2);
            for (var hour = 0; hour <= (week == 0 ? 10 : 166); hour++)
            {
                if (hour is > 0 and <= 40) uses.Add(new(start.AddHours(hour).AddMinutes(-20), model, project, $"s{week}", 0, 0, 0, 0, 5_000));
                read.Add(new(start.AddHours(hour), name, 100 - Math.Min(hour, 40), start.AddDays(7), source, who, person));
            }
        }
        return (read, uses);
    }

    private static readonly Limit Weekly = new("Weekly", 90, Now.AddDays(5), TimeSpan.FromDays(7));
    private static LimitEntry Entry(Account account, string? who, IReadOnlyList<LimitReading> read, IReadOnlyList<TokenUse>? uses, DateTimeOffset whole = default) =>
        new(account, null, who, null, null, read) { Count = uses is null ? null : new(uses, whole) };
    private static LimitCase Case(params LimitEntry[] with) => new(with[0].Account, Weekly, Now.AddHours(-1), [Weekly], with, [], true);
    private static LimitFacts Look(LimitCase its) => its.Look(Prices, Now);

    [Fact]
    public void What_is_surely_of_one_person_is_counted_and_estimated_without_a_doubt()
    {
        var (read, uses) = Weeks(6, "A");
        var facts = Look(Case(Entry(Codex, "A", read, uses)));
        Assert.Equal((false, Now.AddDays(-2), true, 0L, LimitDoubt.None, NoWorth.None), (facts.HasReset, facts.Since, facts.AreSure, facts.LeftOut, facts.Doubt, facts.Gap));
        Assert.Equal((50_000L, 5_000.0, 7, 6), (facts.Shares!.Whole.Total, facts.Worth.Worth!.Tokens, facts.Worth.Windows, facts.Past.Windows.Count));
    }

    [Fact]
    public void Tokens_of_somebody_else_are_left_out_and_those_of_the_time_between_are_counted_with_a_word()
    {
        // B was signed in until a day ago, and A's week began a day before that.
        var (read, uses) = Weeks(0, "A");
        read = [.. read.Select(r => r.At < Now.AddDays(-2).AddHours(5) ? r with { Who = "B" } : r)];
        var facts = Look(Case(Entry(Codex, "A", read, uses)));
        // The first use lies after the first of B's readings, and the fifth between the last of B and the first of A.
        Assert.Equal((20_000L, 30_000L, LimitDoubt.SomebodyElse), (facts.LeftOut, facts.Shares!.Whole.Total, facts.Doubt));
        // No reading of B since the reset, but one before it.
        read = [new(Now.AddDays(-3), "Weekly", 20, Now.AddDays(1), null, "B"), .. read.Where(r => r.Who == "A")];
        facts = Look(Case(Entry(Codex, "A", read, uses)));
        Assert.Equal((0L, 50_000L, LimitDoubt.SomebodyElse), (facts.LeftOut, facts.Shares!.Whole.Total, facts.Doubt));
        // Without any reading nothing says who it was.
        Assert.Equal(LimitDoubt.SomebodyElse, Look(Case(Entry(Codex, "A", [], uses))).Doubt);
    }

    [Fact]
    public void Windows_in_which_a_joined_entry_was_somebody_elses_count_only_what_was_used_with_the_limit()
    {
        var ((read, uses), (_, more)) = (Weeks(6, "A"), Weeks(6, "A", @"C:\work\site"));
        // The other entry changed hands three weeks ago. Until then its tokens were used with another limit.
        var changed = Now.AddDays(-21);
        var other = read.Select(r => r.At < changed ? r with { Who = "B" } : r).ToList();
        var facts = Look(Case(Entry(Codex, "A", read, uses), Entry(Laptop, "A", other, more)));
        Assert.Equal((LimitDoubt.None, 100_000L), (facts.Doubt, facts.Shares!.Whole.Total));
        // From then on 10,000 tokens went for each percent, and before 5,000 did. Counted as one, that would be 10,000 all the time.
        Assert.Equal(5_000, facts.Worth.Worth!.LeastTokens, 1.0);
        Assert.Equal(10_000, facts.Worth.Worth.MostTokens, 1.0);
        // Nothing says who was signed in there, so no window with its tokens can be measured.
        facts = Look(Case(Entry(Codex, "A", read, uses), Entry(Laptop, "A", [], more)));
        Assert.Equal((LimitDoubt.SomebodyElse, null, NoWorth.Unsure), (facts.Doubt, facts.Worth.Worth, facts.Worth.Why));
    }

    [Fact]
    public void Readings_that_name_nobody_are_shown_as_unsure_and_give_no_estimate()
    {
        var (read, uses) = Weeks(6, null, source: LimitSource.Command);
        var its = new LimitEntry(Usual, LimitSource.Command, null, null, new(null, Command), read) { Count = new(uses, default) };
        var facts = Look(Case(its));
        Assert.Equal((false, LimitDoubt.OtherSignIn, NoWorth.Unsure, 6), (facts.AreSure, facts.Doubt, facts.Worth.Why, facts.Past.Windows.Count));
        // Also when more windows are needed, as they would tell no more.
        Assert.Equal(NoWorth.Unsure, Look(Case(its with { History = read.TakeLast(100).ToList() })).Worth.Why);
    }

    /// Default with your app, and two more entries, of which one is paused and the other signed out. The Code tab of each writes into the usual folder. Three weeks ago
    /// Claude Code was used at the first of them.
    private static LimitCase Three(Func<ListedChat, bool>? isListed = null)
    {
        static List<TokenUse> Made(string by, UseOrigin origin) => [.. Weeks(6, null, @"C:\work\" + by).Uses.Select(u => u with { Session = $"{by} {u.Session}", Origin = origin })];
        ListedChat[] lists = [.. from who in new[] { "you", "client", "guest" } from week in Enumerable.Range(-6, 7) select new ListedChat($"{who} s{week}", who)];
        return Case(new LimitEntry(Usual, LimitSource.App, "org", "you", new(You, null), Weeks(6, "org", source: LimitSource.App, person: "you").Read)
            { Count = new([.. Made("you", UseOrigin.App), .. Made("client", UseOrigin.App), .. Made("guest", UseOrigin.App)], default) }) with
        {
            Beside = [new(Extra, null, null, null, null, []) { Count = new([.. Made("terminal", UseOrigin.Other).Where(u => u.Session.EndsWith("s-3"))], default) }, new(Extra with { Name = "side" }, null, null, null, null, []) { Count = new([], default) }],
            Owners = new(lists.Where(c => isListed?.Invoke(c) != false)),
        };
    }

    [Fact]
    public void The_usual_claude_entry_beside_two_more_has_figures_when_the_lists_say_whose_its_chats_are()
    {
        var its = Three();
        var facts = Look(its);
        Assert.Equal((true, LimitDoubt.None, 100_000L, 50_000L), (facts.AreSure, facts.Doubt, facts.LeftOut, facts.Shares!.Whole.Total));
        Assert.Equal((5_000.0, 6), (facts.Worth.Worth!.Tokens, facts.Worth.Windows));
        // The same chats count for the entry whose window wrote them, though they lie in the usual folder.
        var (usual, read) = (its.With[0], Weeks(6, "org", source: LimitSource.App, person: "client").Read);
        var extra = Look(its with { Account = Extra, With = [new(Extra, LimitSource.App, "org", "client", new(Client, null), read) { Count = new([], default) }], Beside = [usual] });
        Assert.Equal((LimitDoubt.None, 50_000L, "client s0", 5_000.0), (extra.Doubt, extra.Shares!.Whole.Total, Assert.Single(extra.Shares.Chats).First.Session, extra.Worth.Worth!.Tokens));
        Assert.Equal(Usual, extra.Shares.Chats[0].Account);
    }

    [Fact]
    public void A_chat_in_no_list_costs_only_the_windows_it_was_used_in()
    {
        // One chat was deleted in its window, two weeks ago.
        var facts = Look(Three(c => c.Id != "client s-2"));
        Assert.Equal((LimitDoubt.None, 5, 5_000.0), (facts.Doubt, facts.Worth.Windows, facts.Worth.Worth!.Tokens));
        // One of this week. It is counted with a word.
        facts = Look(Three(c => c.Id != "guest s0"));
        Assert.Equal((LimitDoubt.OtherSignIn, 100_000L, 5), (facts.Doubt, facts.Shares!.Whole.Total, facts.Worth.Windows));
        // The entry was removed, and its lists with it.
        facts = Look(Three(c => c.Person != "guest"));
        Assert.Equal((LimitDoubt.OtherSignIn, NoWorth.Unsure), (facts.Doubt, facts.Worth.Why));
        // The same for the limit of another entry, whose chats may be among them.
        var its = Three(c => c.Person != "guest");
        facts = Look(its with { Account = Extra, With = [new(Extra, LimitSource.App, "org", "client", new(Client, null), Weeks(6, "org", source: LimitSource.App, person: "client").Read) { Count = new([], default) }], Beside = [its.With[0]] });
        Assert.Equal((50_000L, NoWorth.Unsure), (facts.Shares!.Whole.Total, facts.Worth.Why));
    }

    [Fact]
    public void What_claude_code_wrote_is_never_certain_whoever_is_signed_in_now()
    {
        var its = Three();
        var usual = its.With[0] with { Count = new([.. its.With[0].Count!.Uses.Select(u => u with { Origin = UseOrigin.Other })], default) };
        // Signed out of Claude Code, or signed in with the same sign-in as the app or with another one.
        foreach (var command in new[] { null, CommandOfYou, Command })
            Assert.Equal((LimitDoubt.OtherSignIn, NoWorth.Unsure), Look(its with { With = [usual with { Logins = new(You, command) }] }) is var none ? (none.Doubt, none.Worth.Why) : default);
        // Its own limits name nobody either.
        var own = usual with { Source = LimitSource.Command, Who = null, Person = null, Logins = new(You, Command), History = Weeks(6, null, source: LimitSource.Command).Read };
        Assert.Equal((LimitDoubt.OtherSignIn, NoWorth.Unsure, 6), Look(its with { With = [own] }) is var unsure ? (unsure.Doubt, unsure.Worth.Why, unsure.Past.Windows.Count) : default);
        // Claude Code at another entry may have used this limit all the time, also when it is signed out there now.
        Assert.Equal(NoWorth.Unsure, Look(its with { Beside = [its.Beside[0] with { Count = usual.Count }] }).Worth.Why);
        // Nothing of its own was used, but nobody can say that it was used elsewhere.
        Assert.Equal((NoWorth.Unsure, 0), Look(its with { With = [its.With[0] with { Count = new([], default) }], Beside = [its.Beside[0] with { Count = usual.Count }] }).Worth is var quiet ? (quiet.Why, quiet.Elsewhere) : default);
        // One whose records can't be counted may hold chats of this one.
        Assert.Equal(NoWorth.NotCounted, Look(its with { Beside = [its.Beside[0] with { Count = null }] }).Worth.Why);
    }

    [Fact]
    public void Nobody_knows_who_was_signed_in_while_nothing_was_read_for_long()
    {
        var (read, uses) = Weeks(6, "A");
        // Nothing was read from the fourth to the eighth hour of this week.
        var its = Look(Case(Entry(Codex, "A", [.. read.Where(r => r.At <= Now.AddDays(-2).AddHours(4) || r.At >= Now.AddDays(-2).AddHours(8))], uses)));
        Assert.Equal((LimitDoubt.SomebodyElse, 50_000L), (its.Doubt, its.Shares!.Whole.Total));
        // Up to three hours are close enough, also after the last reading.
        its = Look(Case(Entry(Codex, "A", [.. read.Where(r => r.At <= Now.AddDays(-2).AddHours(4) || r.At >= Now.AddDays(-2).AddHours(7))], uses)));
        Assert.Equal(LimitDoubt.None, its.Doubt);
        Assert.Equal(LimitDoubt.None, Look(Case(Entry(Codex, "A", [.. read.Where(r => r.At <= Now.AddDays(-2).AddHours(7))], uses))).Doubt);
        Assert.Equal(LimitDoubt.SomebodyElse, Look(Case(Entry(Codex, "A", [.. read.Where(r => r.At <= Now.AddDays(-2).AddHours(6))], uses))).Doubt);
    }

    [Fact]
    public void Windows_of_the_plan_before_are_left_out_of_the_estimate_and_kept_in_the_past()
    {
        var (read, uses) = Weeks(12, "A");
        // The larger plan came six weeks ago, and one percent of it is twice as much.
        var changed = Now.AddDays(-6 * 7 - 2);
        uses = [.. uses.Select(u => u.At < changed ? u with { Output = 2_500 } : u)];
        LimitFacts Of(string? before, string? after, int weeks = 12) =>
            Look(Case(Entry(Codex, "A", [.. read.Where(r => r.At >= Now.AddDays(-7 * weeks - 2)).Select(r => r with { Plan = r.At < changed ? before : after })], uses)));
        var facts = Of("Plus", "Pro");
        Assert.Equal((7, 5_000.0, 5_000.0, 12), (facts.Worth.Windows, facts.Worth.Worth!.LeastTokens, facts.Worth.Worth.MostTokens, facts.Past.Windows.Count));
        // It isn't the service that changed anything.
        Assert.Null(facts.Worth.Change);
        // Readings of before the plan was kept say nothing, so that all go into the comparison.
        foreach (var before in new[] { null, "Pro" }) Assert.Equal(2, Of(before, "Pro").Worth.Change!.Times, 0.01);
        // Only when all name it, it was surely the same.
        Assert.Equal((true, false), (Of("Pro", "Pro").Worth.Change!.IsSamePlan, Of(null, "Pro").Worth.Change!.IsSamePlan));
        // The sign-in of Claude can name an old plan.
        var its2 = Look(Case(new LimitEntry(Usual, LimitSource.App, "A", "A you", new(You, null), [.. read.Select(r => r with { Plan = "Pro", Source = LimitSource.App, Person = "A you" })]) { Count = new([.. uses.Select(u => u with { Origin = UseOrigin.App })], default) }) with { Owners = new(uses.Select(u => new ListedChat(u.Session, "you"))) });
        Assert.Equal((true, false), its2.Worth.Change is { } claude ? (claude.IsOnePlan, claude.IsSamePlan) : default);
        // What it goes by: one percent bought 2,500 tokens before and 5,000 since.
        var change = Of("Pro", "Pro").Worth.Change!;
        Assert.Equal((0.025, 0.05, 6, 7), (Math.Round(change.Was, 4), Math.Round(change.Now, 4), change.Before, change.After));
        // One chat of an added folder since then may have used it too.
        Assert.True(change.IsAlone);
        var its = Case(Entry(Codex, "A", [.. read.Select(r => r with { Plan = "Pro" })], uses));
        LimitEntry Folder(double days) => new(Codex with { Name = "old", DataDir = @"C:\old", IsPlace = true }, null, null, null, null, []) { Count = new([uses[0] with { At = Now.AddDays(-days), Session = "other", Id = 77 }], DateTimeOffset.MinValue) };
        Assert.False(Look(its with { Beside = [Folder(17)] }).Worth.Change!.IsAlone);
        changed = Now.AddDays(-16);
        Assert.Equal((null, NoWorth.NewPlan, 3), Of("Plus", "Pro").Worth is var few ? (few.Worth, few.Why, few.Windows) : default);
    }

    [Fact]
    public void A_history_that_cannot_be_read_is_the_reason_and_not_somebody_else()
    {
        var (_, uses) = Weeks(6, "A");
        var facts = Look(Case(Entry(Codex, "A", [], uses) with { IsUnread = true }));
        Assert.Equal((LimitDoubt.None, NoWorth.Unread, 50_000L), (facts.Doubt, facts.Worth.Why, facts.Shares!.Whole.Total));
        // The same when it is that of an entry that shares the limit.
        var (read, _) = Weeks(6, "A");
        facts = Look(Case(Entry(Codex, "A", read, uses), Entry(Laptop, "A", [], uses) with { IsUnread = true }));
        Assert.Equal((LimitDoubt.None, NoWorth.Unread), (facts.Doubt, facts.Worth.Why));
        Assert.Equal((NoWorth.CountingOff, NoWorth.CountingOff), Look(Case(Entry(Codex, "A", [], null) with { Gap = NoWorth.CountingOff })) is var off ? (off.Gap, off.Worth.Why) : default);
    }

    [Fact]
    public void Claude_entries_of_one_person_have_one_past_each_with_its_own_sign_in()
    {
        var (read, uses) = Weeks(6, "org", source: LimitSource.App, person: "you");
        var both = read.Select((r, i) => (Reading: r, IsFirst: i % 2 == 0)).ToList();
        LimitEntry Of(Account account, bool isFirst, string mark) => new(account, LimitSource.App, mark, mark + " you", new(You, null), [.. both.Where(b => b.IsFirst == isFirst).Select(b => b.Reading with { Who = mark, Person = mark + " you" })]) { Count = new(isFirst ? [.. uses.Select(u => u with { Origin = UseOrigin.App })] : [], default) };
        var its = Case(Of(Usual, true, "x"), Of(Extra, false, "y")) with { Owners = new(uses.Select(u => new ListedChat(u.Session, "you"))) };
        var facts = Look(its);
        Assert.Equal((read.Count, true, 7), (facts.Readings.Count, facts.AreSure, facts.Worth.Worth!.Windows));
        // One that is read with Claude Code has nothing certain to add.
        facts = Look(its with { With = [its.With[0], its.With[1] with { Source = LimitSource.Command, Who = null, Person = null, Logins = new(null, CommandOfYou) }] });
        Assert.Equal((read.Count + 1) / 2, facts.Readings.Count);
    }

    [Fact]
    public void Time_in_which_another_limit_was_used_up_is_not_measured()
    {
        var (read, uses) = Weeks(6, "A");
        // Every day the 5-hour limit is gone from the tenth hour of the week's use on, for four hours, and paid use costs a lot in that time.
        var (five, paid) = (new List<LimitReading>(), new List<TokenUse>());
        for (var week = -6; week <= 0; week++)
        {
            var start = Now.AddDays(week * 7 - 2);
            five.Add(new(start.AddHours(9), "5-hour", 20, start.AddHours(14), null, "A"));
            // Nothing is saved while it stays the same for less than an hour, so what was read last goes on until the reset.
            five.Add(new(start.AddHours(10), "5-hour", 0, start.AddHours(14), null, "A"));
            five.Add(new(start.AddHours(15), "5-hour", 100, start.AddHours(20), null, "A"));
            paid.Add(new(start.AddHours(12).AddMinutes(-10), "gpt-6-sol", "x", "x", 0, 0, 0, 0, 900_000));
        }
        List<LimitReading> all = [.. read.Concat(five).OrderBy(r => r.At)];
        var its = Case(Entry(Codex, "A", all, [.. uses, .. paid]));
        Assert.Equal(5_000, Look(its).Worth.Worth!.MostTokens, 1.0);
        // The same without the other limit's readings, and with one that stops nothing.
        Assert.True(Look(Case(Entry(Codex, "A", read, [.. uses, .. paid]))).Worth.Worth!.Tokens > 20_000);
        Assert.True(Look(its with { Limits = [Weekly, new("5-hour", 100, null, null, Extra: true) { Covers = "Code review" }] }).Worth.Worth!.Tokens > 20_000);
        // Gone nearly all the time.
        all = [.. read.Concat(read.Select(r => r with { Name = "Monthly", Left = 0, Resets = Now.AddDays(20) })).OrderBy(r => r.At)];
        Assert.Equal((null, NoWorth.PaidOtherwise), Look(Case(Entry(Codex, "A", all, uses))).Worth is var none ? (none.Worth, none.Why) : default);
    }

    [Fact]
    public void Every_doubt_about_the_shares_is_named()
    {
        var (read, uses) = Weeks(1, "A");
        var its = Case(Entry(Codex, "A", read, uses));
        Assert.Equal(LimitDoubt.Missing, Look(Case(Entry(Codex, "A", read, uses, Now.AddDays(-1)))).Doubt);
        Assert.Equal((LimitDoubt.OtherModels, NoWorth.SomeModels), Look(its with { Limit = Weekly with { Covers = "Fable" } }) is var some ? (some.Doubt, some.Worth.Why) : default);
        // Used, and nothing was saved of it.
        var silent = Look(Case(its.With[0] with { Count = new([], default) { LastUse = Now.AddDays(-1) } }));
        Assert.Equal((LimitDoubt.NoCounts, 0L), (silent.Doubt, silent.Shares!.Whole.Total));
        Assert.Equal((null, NoWorth.NotCounted, NoWorth.NotCounted), Look(Case(Entry(Codex, "A", read, null))) is var off ? (off.Shares, off.Gap, off.Worth.Why) : default);
        Assert.Equal(NoWorth.Counting, Look(Case(its.With[0] with { Gap = NoWorth.Counting })).Worth.Why);
        Assert.Equal(NoWorth.NoHistory, Look(Case(Entry(Codex, "A", [], uses)) with { IsKept = false }).Worth.Why);
        Assert.Equal(NoWorth.Unrecorded, Look(Case(Entry(Account.Default(Provider.Grok), "A", read, uses))).Worth.Why);
        // It has reset since it was read.
        var ended = Look(its with { Limit = Weekly with { Resets = Now.AddMinutes(-5) } });
        Assert.Equal((true, null, null), (ended.HasReset, ended.Since, ended.Shares));
    }
}
