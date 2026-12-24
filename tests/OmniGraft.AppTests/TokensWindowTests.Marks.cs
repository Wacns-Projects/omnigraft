using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// What the mark on the bars is, in words.
public sealed partial class TokensWindowTests
{
    private const string LeftKey = "Where even use would be by now. A bar ending before it means faster use.", UsedKey = "Where even use would be by now. A bar going past it means faster use.";

    [Fact]
    public void The_mark_is_explained_for_what_the_bars_show()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        // 3 of 5 hours are still to come, so even use would have left 60%.
        var limit = new Limit("5-hour", 25, now.AddHours(3), TimeSpan.FromHours(5));
        LimitRow Row(Limit of, Settings settings) => LimitRow.From(of, settings, now);
        var (left, used) = (Row(limit, new()), Row(limit, new() { ShowUsed = true }));
        Assert.Equal((LeftKey, UsedKey), (MarkKey.For([left])!.Text, MarkKey.For([used])!.Text));
        // The faster one is on the side the words say.
        Assert.True(left.Bar < left.Pace && used.Bar > used.Pace);
        Assert.Equal(("Even use would be at 60% left", "Even use would be at 40% used"), (left.EvenUse, used.EvenUse));
        Assert.EndsWith(", even use would be at 60% left", left.SpokenWithMark);
        Assert.Equal("The mark on a bar: where even use would be by now. A bar ending before it means faster use.", MarkKey.For([left])!.Spoken);

        // Without a mark there is nothing to explain.
        foreach (var plain in new[] { Row(limit, new() { ShowPace = false }), Row(limit with { Window = null }, new()) })
        {
            Assert.Null(MarkKey.For([plain, null]));
            Assert.Equal(plain.Spoken, plain.SpokenWithMark);
        }
        Assert.NotNull(MarkKey.For([null, Row(limit with { Window = null }, new()), left]));
    }

    [Fact]
    public void The_accounts_say_once_what_the_mark_is_and_only_while_there_is_one() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        Assert.Equal(LeftKey, Assert.Single(KeysIn(window.Accounts)).Text);
        Assert.Equal("The mark on a bar: where even use would be by now. A bar ending before it means faster use.", UIElementAutomationPeer.CreatePeerForElement(KeysIn(window.Accounts)[0]).GetName());
        Assert.All(BarsIn(window.Accounts), b => Assert.Contains("even use would be at", NameOf(b)));
        Assert.NotEmpty(BarsIn(window.Accounts));

        model.ShowUsed = true;
        await Settle(window);
        Assert.Equal(UsedKey, Assert.Single(KeysIn(window.Accounts)).Text);
        model.ShowPace = false;
        await Settle(window);
        Assert.Empty(KeysIn(window.Accounts));
        Assert.All(BarsIn(window.Accounts), b => Assert.DoesNotContain("even use", NameOf(b)));
        model.ShowPace = true;
        // No account is on screen then.
        model.Search = "no such account";
        await Settle(window);
        Assert.Empty(KeysIn(window.Accounts));
        model.Search = "";
        await Settle(window);
        Assert.Single(KeysIn(window.Accounts));
        window.Close();
    });

    [Fact]
    public void The_details_explain_the_mark_when_the_list_does_not() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var row = model.Rows.First(r => r.Limits.Any(l => l.ShowsPace));
        await Widen(window, 1000);
        window.Accounts.Choose(row);
        await Settle(window);
        // Beside the list, once is enough.
        Assert.Single(KeysIn(window.Accounts));
        Assert.False(window.Accounts.Pane.IsAncestorOf(KeysIn(window.Accounts)[0]));
        // Rings have no mark, but the details have bars.
        model.Rings = true;
        await Settle(window);
        Assert.True(window.Accounts.Pane.IsAncestorOf(Assert.Single(KeysIn(window.Accounts))));
        window.Accounts.Choose(null);
        await Settle(window);
        Assert.Empty(KeysIn(window.Accounts));
        model.Rings = false;
        // Over a part of the list, and over all of it.
        foreach (var width in new[] { 860, 450 })
        {
            await Widen(window, width);
            window.Accounts.Choose(row);
            await Settle(window);
            Assert.True(window.Accounts.Pane.IsAncestorOf(Assert.Single(KeysIn(window.Accounts))));
        }
        window.Accounts.Choose(null);
        await Settle(window);
        Assert.False(window.Accounts.Pane.IsAncestorOf(Assert.Single(KeysIn(window.Accounts))));
        window.Close();
    });

    [Fact]
    public void Folded_accounts_have_a_bar_to_explain_also_with_rings() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(before: m => (m.Layout, m.Rings) = (Layout.Lines, true));
        Assert.Single(KeysIn(window.Accounts));
        foreach (var fold in Inside<Button>(window.Accounts).Where(b => b.IsVisible && b.DataContext is AccountRow { CanFold: true } row && NameOf(b) == row.FoldSpoken).ToList())
            fold.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Empty(KeysIn(window.Accounts));
        window.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_panel_says_once_what_the_mark_is(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var model = await Demo();
        var panel = new TrayPanel(model, () => { });
        var content = panel.Content;
        panel.Content = null;
        var host = new Window { Left = -20_000, Top = 0, Width = panel.Width, Resources = panel.Resources, DataContext = model, Content = content, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        host.Show();
        await Idle(host);
        var key = Assert.Single(KeysIn(host));
        Assert.Equal(LeftKey, key.Text);
        Assert.InRange(key.TransformToAncestor(host).TransformBounds(new(key.RenderSize)).Right, 1, host.ActualWidth);
        Assert.All(BarsIn(host), b => Assert.Contains("even use would be at", NameOf(b)));
        model.ShowPace = false;
        await Idle(host);
        Assert.Empty(KeysIn(host));
        host.Close();
    }));

    [Fact]
    public void The_window_of_a_limit_says_what_its_mark_is() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = new LimitWindow(null, model, model.Rows.First(r => r.Limits.Any(l => l.ShowsPace))) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        await Idle(window);
        Assert.Equal(LeftKey, Assert.Single(KeysIn(window)).Text);
        model.ShowPace = false;
        await Idle(window);
        Assert.Empty(KeysIn(window));
        window.Close();
    });

    [Fact]
    public void The_small_window_has_no_mark_and_says_nothing_of_one() => OnWindowThread(async () =>
    {
        var window = new MiniWindow(await Demo()) { Left = -20_000, Top = 0 };
        window.Show();
        await Idle(window);
        Assert.NotEmpty(BarsIn(window));
        Assert.All(BarsIn(window), b => Assert.DoesNotContain("even use", NameOf(b)));
        Assert.Empty(KeysIn(window));
        window.Close();
    });

    private static List<TextBlock> KeysIn(DependencyObject whole) => Inside<TextBlock>(whole).Where(t => t.IsVisible && t.DataContext is MarkKey).ToList();
    private static List<ProgressBar> BarsIn(DependencyObject whole) => Inside<ProgressBar>(whole).Where(b => b.IsVisible && b.DataContext is LimitRow).ToList();
    private static string NameOf(UIElement part) => UIElementAutomationPeer.CreatePeerForElement(part).GetName();
}
