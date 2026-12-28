using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Chats that lie at two entries, and use at entries and folders beside the limit.
public sealed partial class LimitCaseTests
{
    /// Each reply with a mark of its own, as in the records. The same marks are the same replies.
    private static List<TokenUse> Marked(IEnumerable<TokenUse> uses, ulong from = 1) => [.. uses.Select((u, i) => u with { Id = from + (ulong)i })];
    private static readonly Account OldPc = new TokenPlace(Provider.ChatGpt, "old", @"D:\old\.codex").ToAccount();
    private static LimitEntry Next(Account account, IReadOnlyList<LimitReading> read, IReadOnlyList<TokenUse> uses, string? now = null) =>
        new LimitEntry(account, null, null, null, null, read) { Count = new(uses, default) }.NextTo("one", null, now is null ? null : new(true, null) { Allowance = now });
    private static List<LimitReading> Of(Account account, string who, IEnumerable<LimitReading> read) => [.. read.Select(r => r with { Who = Figures.Mark(account, who) })];

    [Fact]
    public void A_chat_that_was_copied_to_another_claude_account_counts_once()
    {
        var its = Three();
        var usual = its.With[0] with { Count = new(Marked(its.With[0].Count!.Uses), default) };
        // Its record is the same at the other entry, and only the first window lists it.
        var copy = usual.Count.Uses.Where(u => u.Session.StartsWith("you")).ToList();
        var facts = Look(its with { With = [usual], Beside = [its.Beside[0] with { Count = new(copy, default) }] });
        Assert.Equal((LimitDoubt.None, 100_000L, 50_000L, 5_000.0), (facts.Doubt, facts.LeftOut, facts.Shares!.Whole.Total, facts.Worth.Worth!.Tokens));
        Assert.Equal((Usual, "you s0"), Assert.Single(facts.Shares.Chats) is var chat ? (chat.Account, chat.First.Session) : default);
        // The fuller count is the right one.
        facts = Look(its with { With = [usual], Beside = [its.Beside[0] with { Count = new([.. copy.Select(u => u with { Output = 6_000 })], default) }] });
        Assert.Equal((60_000L, 6_000.0), (facts.Shares!.Whole.Total, facts.Worth.Worth!.Tokens));
        // Replies without a mark are never taken for the same.
        Assert.Equal(100_000L, Look(its with { Beside = [its.Beside[0] with { Count = new([.. copy.Select(u => u with { Id = 0 })], default) }] }).Shares!.Whole.Total);
    }

    [Fact]
    public void A_copy_at_an_entry_that_shares_the_limit_counts_once_and_one_at_somebody_elses_is_not_certain()
    {
        var (read, uses) = Weeks(6, "x");
        var (mine, marked) = (Of(Codex, "one", read), Marked(uses));
        var its = Entry(Codex, Figures.Mark(Codex, "one"), mine, marked);
        var facts = Look(Case(its, Entry(Laptop, "A", [.. read.Select(r => r with { Who = "A" })], marked)));
        Assert.Equal((LimitDoubt.None, 50_000L, 5_000.0), (facts.Doubt, facts.Shares!.Whole.Total, facts.Worth.Worth!.Tokens));
        Assert.Equal(Codex, Assert.Single(facts.Shares.Chats).Account);
        // Nothing says at which of the two it was made.
        foreach (var both in new[] { Case(its, Entry(Laptop, "A", [.. read.Select(r => r with { Who = "B" })], marked)), Case(its) with { Beside = [Next(Laptop, Of(Laptop, "two", read), marked, "two")] } })
            Assert.Equal((LimitDoubt.SomebodyElse, 50_000L, 0L, NoWorth.Unsure), Look(both) is var unsure ? (unsure.Doubt, unsure.Shares!.Whole.Total, unsure.LeftOut, unsure.Worth.Why) : default);
        // The folder of an old PC holds the same chats again, and says nothing new about them.
        facts = Look(Case(its) with { Beside = [Next(OldPc, [], marked)] });
        Assert.Equal((LimitDoubt.None, 50_000L, 5_000.0), (facts.Doubt, facts.Shares!.Whole.Total, facts.Worth.Worth!.Tokens));
    }

    [Fact]
    public void Use_at_another_entry_of_the_app_counts_by_who_was_signed_in_there()
    {
        var ((read, uses), (_, more)) = (Weeks(6, "x"), Weeks(6, "x", @"C:\work\site"));
        var its = Case(Entry(Codex, Figures.Mark(Codex, "one"), Of(Codex, "one", read), uses));
        LimitFacts With(IEnumerable<LimitReading> past, string? now, Account? account = null) => Look(its with { Beside = [Next(account ?? Laptop, [.. past], more, now)] });
        // It was signed in to the same account until its checks were turned off, or until yesterday.
        var facts = With(Of(Laptop, "one", read), null);
        Assert.Equal((LimitDoubt.None, 100_000L, 10_000.0), (facts.Doubt, facts.Shares!.Whole.Total, facts.Worth.Worth!.Tokens));
        // Two people with an entry each keep their estimates, though nothing was read for days.
        foreach (var past in new[] { Of(Laptop, "two", read), Of(Laptop, "two", read.Where((_, i) => i % 100 == 0)) })
            Assert.Equal((LimitDoubt.None, 50_000L, 5_000.0), With(past, "two") is var two ? (two.Doubt, two.Shares!.Whole.Total, two.Worth.Worth!.Tokens) : default);
        // Nothing is known of what was used there after the last reading, unless somebody else is still signed in.
        var early = Of(Laptop, "two", read.Where(r => r.At < Now.AddDays(-3)));
        Assert.Equal((LimitDoubt.None, 7), With(early, "two") is var still ? (still.Doubt, still.Worth.Windows) : default);
        foreach (var now in new[] { null, "one" }) Assert.Equal((LimitDoubt.Beside, 50_000L, 6), With(early, now) is var left ? (left.Doubt, left.Shares!.Whole.Total, left.Worth.Windows) : default);
        // Without any reading, and in an added folder, nobody knows. What was used is still not nothing.
        foreach (var account in new[] { Laptop, OldPc }) Assert.Equal((LimitDoubt.Beside, 50_000L, NoWorth.Unsure), With([], null, account) is var none ? (none.Doubt, none.Shares!.Whole.Total, none.Worth.Why) : default);
        // An email address alone doesn't say that two entries have one allowance.
        var byEmail = new LimitEntry(Laptop, null, null, null, null, Of(Laptop, "one", read)) { Count = new(more, default) }.NextTo(null, "one", new(true, "one"));
        Assert.Equal((LimitDoubt.Beside, 50_000L), Look(its with { Beside = [byEmail] }) is var likely ? (likely.Doubt, likely.Shares!.Whole.Total) : default);
    }

    [Fact]
    public void An_entry_that_never_had_a_reading_goes_by_who_is_signed_in_there()
    {
        var ((read, uses), (_, more)) = (Weeks(6, "x"), Weeks(6, "x", @"C:\work\site"));
        var its = Case(Entry(Codex, Figures.Mark(Codex, "one"), Of(Codex, "one", read), uses));
        LimitFacts With(SignIn? now, params LimitReading[] past) => Look(its with { Beside = [(new LimitEntry(Laptop, null, null, null, null, past) { Count = new(more, default) }).NextTo("one", "you@example.com", now)] });
        // An API key names nobody and has no limits. Neither has an account whose service gives none.
        foreach (var other in new SignIn[] { new(true, null), new(true, "client@example.com") { Allowance = "two" } })
            Assert.Equal((LimitDoubt.None, 50_000L, 5_000.0), With(other) is var facts ? (facts.Doubt, facts.Shares!.Whole.Total, facts.Worth.Worth?.Tokens) : default);
        // Nobody knows with the same account, without a sign-in, with one that can't be read, and when somebody without a name was there before.
        foreach (var other in new SignIn?[] { new(true, "you@example.com") { Allowance = "one" }, new(false, null), new(null, null), null }) Assert.Equal((LimitDoubt.Beside, NoWorth.Unsure), With(other) is var facts ? (facts.Doubt, facts.Worth.Why) : default);
        Assert.Equal(NoWorth.Unsure, With(new(true, null), read[0] with { Who = null }).Worth.Why);
        // Nor when its history couldn't be read.
        var unread = new LimitEntry(Laptop, null, null, null, null, []) { Count = new(more, default), IsUnread = true }.NextTo("one", null, new(true, null));
        Assert.Equal((LimitDoubt.Beside, NoWorth.Unsure), Look(its with { Beside = [unread] }) is var hidden ? (hidden.Doubt, hidden.Worth.Why) : default);
    }

    [Fact]
    public void An_added_folder_takes_older_windows_away_only_while_it_is_in_use()
    {
        var (read, uses) = Weeks(10, "A");
        // Claude Code deletes chats after some weeks, so that nothing older is certain at the first count.
        LimitFacts With(double days) => Look(Case(Entry(Codex, "A", read, uses)) with { Beside = [Next(OldPc, [], []) with { Count = new([uses[0] with { At = Now.AddDays(-days) }], Now.AddDays(-29)) }] });
        Assert.Equal((LimitDoubt.None, NoWorth.None, 11), With(365) is var old ? (old.Doubt, old.Worth.Why, old.Worth.Windows) : default);
        Assert.Equal((NoWorth.TooFew, 4), With(8).Worth is var used ? (used.Why, used.Windows) : default);
    }

    [Fact]
    public void Tokens_that_may_be_of_the_limit_are_told_when_none_surely_are()
    {
        var its = Three(c => c.Person != "guest");
        var facts = Look(its with { With = [its.With[0] with { Count = new([], default) }], Beside = [its.With[0] with { Account = Extra, Count = new([.. its.With[0].Count!.Uses.Where(u => u.Session.StartsWith("guest"))], default) }] });
        Assert.Equal((LimitDoubt.Beside, 0L), (facts.Doubt, facts.Shares!.Whole.Total));
        // Not when that was before the reset.
        Assert.Equal(LimitDoubt.None, Look(Three()).Doubt);
    }

    [Fact]
    public void A_folder_that_cannot_be_found_costs_what_it_may_be_missing()
    {
        var (read, uses) = Weeks(8, "A");
        LimitFacts With(Account account, DateTimeOffset? counted, IReadOnlyList<TokenUse> its) => Look(Case(Entry(Codex, "A", read, uses)) with { Beside = [(Next(account, [], its) with { Count = new(its, default) { Counted = counted } }).Lost()] });
        var old = new List<TokenUse> { uses[0] with { At = Now.AddDays(-80) } };
        // What was used in it since isn't known, and neither is anything of one that was never counted.
        Assert.Equal((NoWorth.NotCounted, NoWorth.NotCounted), (With(Laptop, Now.AddDays(-1), old).Worth.Why, With(OldPc, null, []).Worth.Why));
        // An old folder that wasn't in use any more when it was counted.
        Assert.Equal((NoWorth.None, NoWorth.None, 9), With(OldPc, Now.AddDays(-60), old) is var kept ? (kept.Gap, kept.Worth.Why, kept.Worth.Windows) : default);
        // One that was in use then can be told about until that time.
        var late = new List<TokenUse> { uses[0] with { At = Now.AddDays(-11) } };
        Assert.Equal((NoWorth.None, 7), With(OldPc, Now.AddDays(-10), late).Worth is var until ? (until.Why, until.Windows) : default);
        Assert.Equal(NoWorth.NotCounted, With(OldPc, Now.AddDays(-40), [late[0] with { At = Now.AddDays(-41) }]).Worth.Why);
    }

    [Fact]
    public void A_history_of_claude_that_cannot_be_read_does_not_hide_whose_chats_are_unknown()
    {
        var its = Three(c => c.Id != "guest s0");
        Assert.Equal((LimitDoubt.OtherSignIn, NoWorth.Unread), Look(its with { With = [its.With[0] with { History = [], IsUnread = true }] }) is var facts ? (facts.Doubt, facts.Worth.Why) : default);
    }

    [Fact]
    public void A_limit_of_one_model_that_is_gone_from_the_account_never_stopped_the_others()
    {
        var its = Three();
        LimitFacts With(string name, bool isExtra) => Look(its with { With = [its.With[0] with { History = [.. its.With[0].History.Concat(its.With[0].History.Select(r => r with { Name = name, Left = 0, Extra = isExtra })).OrderBy(r => r.At)] }] });
        // Also in lines from before that was kept.
        foreach (var isExtra in new[] { true, false }) Assert.Equal((NoWorth.None, 5_000.0), With("Opus weekly", isExtra).Worth is var worth ? (worth.Why, worth.Worth!.Tokens) : default);
        Assert.Equal(NoWorth.PaidOtherwise, With("5-hour", false).Worth.Why);
        Assert.Equal((true, false, false), (new LimitReading(Now, "Code review", 0, null, Extra: true).IsExtra(Provider.ChatGpt), new LimitReading(Now, "Code review", 0, null).IsExtra(Provider.ChatGpt), new LimitReading(Now, "Weekly", 0, null).IsExtra(Provider.Claude)));
        Assert.DoesNotContain("Extra", System.Text.Json.JsonSerializer.Serialize(new LimitReading(Now, "Weekly", 0, null)));
    }

    [Fact]
    public void Without_a_history_no_more_windows_are_promised()
    {
        var (read, uses) = Weeks(2, "A");
        var its = Case(Entry(Codex, "A", read, uses));
        Assert.Equal((NoWorth.TooFew, NoWorth.NoHistory), (Look(its).Worth.Why, Look(its with { IsKept = false }).Worth.Why));
        var changed = its with { With = [its.With[0] with { History = [.. read.Select(r => r with { Plan = r.At < Now.AddDays(-9) ? "Plus" : "Pro" })] }] };
        Assert.Equal((NoWorth.NewPlan, NoWorth.NoHistory), (Look(changed).Worth.Why, Look(changed with { IsKept = false }).Worth.Why));
        (read, uses) = Weeks(6, "A");
        Assert.Equal(5_000, Look(Case(Entry(Codex, "A", read, uses)) with { IsKept = false }).Worth.Worth!.Tokens);
    }
}
