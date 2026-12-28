using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class EarlyResetsTests
{
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero);
    private static LimitReading Read(double hours, double left, double resets, int? saved = null) => new(Now.AddHours(hours), "Weekly", left, Now.AddHours(resets), null, "A", null, "Pro", false, saved);
    /// 40% left with three days to go, all of it back, and the next reading.
    private static readonly LimitReading[] Given = [Read(0, 45, 72), Read(1, 40, 72), Read(2, 100, 170), Read(3, 97, 170)];
    private static IReadOnlyList<EarlyReset> Of(Provider app = Provider.Grok, params LimitReading[] all) => EarlyResets.Of(all, app);

    [Fact]
    public void A_limit_that_is_back_before_its_time_is_found_once_the_next_reading_says_so()
    {
        Assert.Equal(new EarlyReset(Now.AddHours(2), Now.AddHours(72), 40, 100, false, false), Assert.Single(Of(all: Given)));
        Assert.Empty(Of(all: Given[..3]));
        // The service has no reset until the limit is used again.
        Assert.Single(Of(all: [.. Given[..2], Given[2] with { Resets = null }, Given[3]]));
        // Each of two is found.
        Assert.Equal(2, Of(all: [.. Given, Read(19, 52, 170), Read(20, 50, 170), Read(21, 100, 190), Read(22, 100, 190)]).Count);
    }

    [Fact]
    public void What_can_be_something_else_is_not_called_an_early_reset()
    {
        void None(params LimitReading[] all) => Assert.Empty(Of(all: all));
        // In time, or a little before it.
        None(Read(-1, 45, 1), Read(0, 40, 1), Read(2, 100, 169), Read(3, 100, 169));
        None(Read(-1, 45, 2.5), Read(0, 40, 2.5), Read(2, 100, 169), Read(3, 100, 169));
        // One odd answer of the service, also when it is an old one that comes after the reset.
        None(Given[0], Given[1], Given[2], Read(3, 40, 72), Read(4, 39, 72));
        None(Read(0, 5, 1), Read(2, 100, 169), Read(3, 5, 1), Read(4, 100, 169), Read(5, 100, 169));
        // One odd answer that is too low, or low readings of the window before.
        None(Read(0, 95, 72), Read(1, 40, 72), Read(2, 95, 72), Read(3, 95, 72));
        None(Read(-90, 10, -80), Read(1, 40, 72), Read(2, 100, 170), Read(3, 100, 170));
        // Only a part of it, rounding, or a limit that nearly nobody used.
        None(Given[0], Given[1], Read(2, 70, 72), Read(3, 70, 72));
        None(Read(-1, 93, 72), Read(0, 92, 72), Read(1, 100, 170), Read(2, 100, 170));
        // More left until the same time: the limit only became larger, such as by a new plan.
        None(Given[0], Given[1], Read(2, 100, 72), Read(3, 100, 72));
        None(Given[0], Given[1], Read(2, 100, 170), Read(3, 100, 72));
        // Another window, which ends before this one.
        None(Given[0], Given[1], Read(2, 100, 5), Read(3, 100, 5));
        foreach (var change in new Func<LimitReading, LimitReading>[]
        {
            r => r with { Plan = "Max" }, r => r with { Plan = null }, r => r with { Who = "B" }, r => r with { Who = null }, r => r with { Source = "app" }, r => r with { Person = "p" },
        })
        {
            None(Given[0], Given[1], change(Given[2]), change(Given[3]));
            None(Given[0], Given[1], Given[2], change(Given[3]));
        }
        foreach (var unknown in new Func<LimitReading, LimitReading>[] { r => r with { Plan = null }, r => r with { Who = null }, r => r with { Resets = null } }) None([.. Given.Select(unknown)]);
    }

    [Fact]
    public void Claude_needs_the_person_and_chatgpt_can_have_used_a_saved_reset()
    {
        // The mark of Claude's organisation alone can be of two people.
        Assert.Empty(Of(Provider.Claude, Given));
        Assert.Single(Of(Provider.Claude, [.. Given.Select(r => r with { Person = "p" })]));
        // Its plan is only what the sign-in on this PC says.
        Assert.True(Assert.Single(Of(Provider.Claude, [.. Given.Select(r => r with { Person = "p" })])).MayBePlan);
        Assert.False(Assert.Single(Of(Provider.ChatGpt, Given)).MayBePlan);
        // Without a count, nobody knows whether there was one.
        Assert.True(Assert.Single(Of(Provider.ChatGpt, Given)).MayBeSaved);
        IReadOnlyList<EarlyReset> Saved(int? before, int? after) => Of(Provider.ChatGpt, [.. Given.Select((r, i) => r with { Saved = i < 2 ? before : after })]);
        Assert.False(Assert.Single(Saved(2, 2)).MayBeSaved);
        Assert.Single(Saved(1, 2));
        foreach (var (before, after) in new (int?, int?)[] { (2, 1), (1, null) }) Assert.Empty(Saved(before, after));
        // Where there was none, none was used, whatever comes after.
        foreach (var after in new int?[] { 0, 1, null }) Assert.False(Assert.Single(Saved(0, after)).MayBeSaved);
    }

    [Fact]
    public void More_money_to_spend_is_no_reset()
    {
        IReadOnlyList<EarlyReset> Named(string name) => Of(Provider.ChatGpt, [.. Given.Select(r => r with { Name = name, Extra = true })]);
        Assert.Empty(Named("Personal spending"));
        Assert.Single(Named("Codex Spark weekly"));
    }
}
