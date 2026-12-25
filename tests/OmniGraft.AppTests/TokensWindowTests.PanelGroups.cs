using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// How the panel by the clock is grouped, and how large it is.
public sealed partial class TokensWindowTests
{
    private static async Task<(Window Host, FrameworkElement Root)> PanelIn(MainModel model)
    {
        // The panel itself would move to the clock, on the screen of whoever runs this.
        var panel = new TrayPanel(model, () => { });
        var (root, content) = ((FrameworkElement)panel.FindName("Root"), panel.Content);
        panel.Content = null;
        var host = new Window { Left = -20_000, Top = 0, Width = panel.Width, SizeToContent = SizeToContent.Height, Resources = panel.Resources, DataContext = model, Content = content, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        host.Show();
        await Settle(host);
        return (host, root);
    }

    internal static string PanelOf(MainModel model) => string.Join(" | ", model.PanelGroups.Select(g => $"{g.Label}: {string.Join(",", g.Rows.Select(r => r.Name))}"));

    [Fact]
    public void The_panel_groups_by_app_by_first_tag_or_not_at_all() => OnWindowThread(async () =>
    {
        var backend = Four();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        Assert.Equal("Claude: Default,work,new | ChatGPT: one,two,three,four", PanelOf(model));
        Assert.Equal("", model.PanelNote);
        var before = model.PanelGroups[1];
        model.MoveApp(Provider.ChatGpt, up: true);
        Assert.StartsWith("ChatGPT: ", PanelOf(model));
        // The same group in another place, so the keyboard stays on its button.
        Assert.Same(before, model.PanelGroups[0]);

        // “two” is Client, Berlin and Night, and stands once.
        model.PanelGrouping = PanelGrouping.Tag;
        Assert.Equal("#Berlin: four | #Client: two | Without a tag: one,three,Default,work,new", PanelOf(model));
        Assert.Equal("An account stands under its first tag", model.PanelNote);
        Assert.Equal(("ChatGPT", "Claude"), (model.PanelGroups[2].Rows[0].PanelApp, model.PanelGroups[2].Rows[2].PanelApp));

        // What is looked for in the window is not what the panel is for.
        var all = PanelOf(model);
        model.Tag = "Berlin";
        Assert.Equal(all, PanelOf(model));
        model.Tag = "";

        model.PanelGrouping = PanelGrouping.Nothing;
        Assert.Equal(": one,two,three,four,Default,work,new", PanelOf(model));
        model.PanelGrouping = PanelGrouping.App;
        Assert.All(model.PanelGroups.SelectMany(g => g.Rows), r => Assert.Equal("", r.PanelApp));
        model.Show(Provider.Claude, false);
        Assert.DoesNotContain("Claude", PanelOf(model));
    });

    [Fact]
    public void Without_a_tag_to_show_the_panel_is_grouped_by_app() => OnWindowThread(async () =>
    {
        var none = new MainModel(new FakeBackend(), () => AppTests.Now);
        await none.LoadAsync();
        none.PanelGrouping = PanelGrouping.Tag;
        Assert.StartsWith("Claude: ", PanelOf(none));
        Assert.Contains("until an account has a tag", none.PanelNote);
    });

    [Theory]
    [InlineData(nameof(PanelGrouping.App), 1)]
    [InlineData(nameof(PanelGrouping.Tag), 1)]
    [InlineData(nameof(PanelGrouping.Nothing), 2.25)]
    public void A_compact_panel_has_one_limit_for_each_account_and_all_problems(string by, double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var (model, grouping) = (await Demo(), Enum.Parse<PanelGrouping>(by));
        (model.PanelGrouping, model.PanelSize) = (grouping, PanelSize.Roomy);
        var (host, root) = await PanelIn(model);
        List<TextBlock> Texts() => Inside<TextBlock>(root).Where(t => t.IsVisible && t.Text.Length > 0).ToList();
        double Tall() => Inside<Border>(root).Where(b => b.Name == "Line").Sum(b => b.ActualHeight);
        var button = Inside<Button>(root).Where(b => b.Name == "OpenButton").ElementAt(1);
        button.Focus();
        var (roomy, limits) = (Tall(), Texts().Count(t => t.Text.EndsWith("% left")));
        var rows = model.PanelGroups.SelectMany(g => g.Rows).ToList();
        Assert.Equal(rows.Sum(r => (r.PanelTightest is null ? 0 : 1) + r.PanelOthers.Count), limits);

        model.PanelSize = PanelSize.Compact;
        await Settle(host);
        Assert.Equal(rows.Count(r => r.PanelTightest is not null), Texts().Count(t => t.Text.EndsWith("% left")));
        Assert.InRange(Tall(), 1, roomy * 0.75);
        // A time to wait for is what a low one needs. The others are said under the mouse and by the button.
        Assert.All(Texts().Where(t => t.Name == "Resets"), t => Assert.True(((LimitRow)t.DataContext).IsLow));
        Assert.Contains(Texts(), t => t.Name == "Resets");
        var two = rows.First(r => r.PanelOthers.Count > 0);
        Assert.Equal(1 + two.PanelOthers.Count, two.PanelMore.Split('\n').Length);
        Assert.Equal(two.PanelMore, AutomationProperties.GetHelpText(Inside<Button>(root).Single(b => b.Name == "OpenButton" && b.DataContext == two)));
        // Nothing that is wrong is left out.
        Assert.Contains(Texts(), t => t.Text.StartsWith("ChatGPT didn"));
        Assert.Contains(Texts(), t => t.Text.Contains("Not signed in"));
        Assert.Contains(Texts(), t => t.Text == "Low");
        Assert.Contains(Texts(), t => t.Text.StartsWith("Read with"));
        // The headings, and the app where there is none of its own.
        Assert.Equal(grouping == PanelGrouping.App, Texts().Any(t => AutomationProperties.GetHeadingLevel(t) == AutomationHeadingLevel.Level2 && t.Text == "Claude"));
        Assert.Equal(grouping != PanelGrouping.App, Texts().Any(t => t.Name == "Brief" && t.Text == "Claude"));
        Assert.Equal(grouping == PanelGrouping.Nothing, !Texts().Any(t => AutomationProperties.GetHeadingLevel(t) == AutomationHeadingLevel.Level2));
        Assert.All(Texts(), t => Assert.InRange(t.TransformToAncestor(root).TransformBounds(new(0, 0, t.ActualWidth, 1)).Right, 1, root.ActualWidth + 0.5));
        // New figures leave the keyboard where it is.
        await model.RefreshAsync();
        await Settle(host);
        Assert.Same(button, HeldIn(host));
        host.Close();
    }));

    [Fact]
    public void Settings_choose_how_the_panel_is_grouped_and_how_large_it_is() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        var box = page.PanelBox;
        Assert.Equal(("App", "Roomy, with every limit"), (box.GroupingChoice.Text, box.SizeChoice.Text));
        var told = new List<string>();
        MainWindow.Told += told.Add;
        box.GroupingChoice.SelectedIndex = 1;
        MainWindow.Told -= told.Add;
        Assert.Equal([model.PanelNote], told);
        box.SizeChoice.SelectedIndex = 1;
        await Idle(window);
        Assert.Equal((PanelGrouping.Tag, PanelSize.Compact), (model.Settings.PanelGrouping, model.Settings.PanelSize));
        Assert.Contains(Inside<TextBlock>(box), t => t.IsVisible && t.Text == model.PanelNote);
        window.Close();
    });

    [Fact]
    public void A_compact_panel_shows_every_low_limit_and_its_words_follow_each_reading() => OnWindowThread(async () =>
    {
        var now = AppTests.Now;
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => now) { PanelSize = PanelSize.Compact };
        await model.LoadAsync();
        var (host, root) = await PanelIn(model);
        var row = model.Rows.Single(r => r.Name == "work");
        async Task Read(params Limit[] limits)
        {
            // Not so soon that it is left out.
            now += TimeSpan.FromMinutes(10);
            backend.Limits["work"] = [.. limits];
            await model.RefreshAsync();
            await Settle(host);
        }
        List<string> Said() => Inside<TextBlock>(root).Where(t => t.IsVisible && t.Text.Length > 0 && t.DataContext is LimitRow).Select(t => t.Text).ToList();
        FrameworkElement Named(string name) => Inside<FrameworkElement>(root).Single(e => e.Name == name && e.DataContext == row);
        var (hours, days) = (AppTests.Now.AddHours(3), AppTests.Now.AddDays(3));

        // One for a single kind of work, of which no badge tells.
        await Read(new("5-hour", 70, hours), new("Weekly", 60, days), new("Opus weekly", 0, days, Extra: true));
        var used = row.PanelOthers.Single(l => l.Name == "Opus weekly");
        Assert.DoesNotContain(row.PanelBadge, new[] { "Low", "Used up" });
        Assert.All(new[] { "Weekly", "Opus weekly", used.LeftText, used.Resets }, t => Assert.Contains(t, Said()));
        Assert.DoesNotContain("5-hour", Said());
        // The only one there is, used up.
        await Read(new Limit("5-hour", 0, hours));
        Assert.All(new[] { "5-hour", row.PanelTightest!.LeftText, row.PanelTightest.Resets }, t => Assert.Contains(t, Said()));

        foreach (var left in new[] { 61, 41 })
        {
            await Read(new("5-hour", left, hours), new("Weekly", 90, days));
            foreach (var said in new[] { AutomationProperties.GetHelpText(Named("OpenButton")), Named("OpenButton").ToolTip, Named("Line").ToolTip })
                Assert.Contains($"{left}% left", (string)said);
        }
        // Beside one that is pinned and has much left.
        model.SaveLimitChoices(model.LimitChoices().Select(c => c with { Pinned = c.App == Provider.Claude && c.Name == "5-hour" }));
        await Read(new("5-hour", 90, hours), new("Weekly", 0, days));
        Assert.Equal("5-hour", row.PanelTightest!.Name);
        Assert.All(new[] { "5-hour", "Weekly", row.PanelOthers[0].LeftText, row.PanelOthers[0].Resets }, t => Assert.Contains(t, Said()));
        // The badge doesn't touch the name.
        await Read(new Limit("5-hour", 3, hours));
        var (name, badge) = (Inside<TextBlock>(root).Single(t => t.DataContext == row && t.Text == "work"), Named("BadgeBeside"));
        Assert.InRange(badge.TranslatePoint(default, root).Y - name.TranslatePoint(new(0, name.ActualHeight), root).Y, 3, 8);
        host.Close();
    });

    [Fact]
    public void Without_a_button_the_keyboard_stops_at_the_limits_of_a_compact_account() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.WatchAsync(@"C:\Users\x\.claude");
        await model.RefreshAsync();
        var (host, root) = await PanelIn(model);
        PanelLimit Of(string name) => Inside<PanelLimit>(root).Single(e => ((AccountRow)e.DataContext).Name == name);
        Assert.False(Of("side").Focusable);
        model.PanelSize = PanelSize.Compact;
        await Settle(host);
        var side = Of("side");
        // By the keyboard, from the first stop on.
        Inside<Button>(root).First(b => b.IsVisible && b.IsEnabled).Focus();
        for (var i = 0; i < 30 && !side.IsKeyboardFocused; i++) ((UIElement)HeldIn(host)!).MoveFocus(new(System.Windows.Input.FocusNavigationDirection.Next));
        Assert.True(side.IsKeyboardFocused);
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(side);
        Assert.True(peer.IsControlElement() && peer.IsKeyboardFocusable());
        var row = (AccountRow)side.DataContext;
        Assert.All(row.AllLimits, l => Assert.Contains(l.Spoken, peer.GetName()));
        Assert.Contains("side", peer.GetName());
        // The healthy ones stood below it before.
        Assert.NotEmpty(row.PanelOthers);
        Assert.DoesNotContain(Inside<TextBlock>(root), t => t.IsVisible && t.DataContext is LimitRow { IsLow: false } l && row.PanelOthers.Contains(l));
        // Nor can anything be opened while its app isn't there.
        var other = model.Rows.Single(r => r.Name == "work");
        other.Installed = false;
        Assert.True(other.PanelLimitsStop && Of("work").Focusable);
        other.Installed = true;
        // With a button, that is the one stop.
        Assert.False(Of("work").Focusable);
        Assert.False(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(Of("work")).IsControlElement());
        host.Close();
    });

    [Theory]
    [InlineData("Claudette", "Claude")]
    [InlineData("claude", "")]
    [InlineData("Claude 2", "")]
    [InlineData("Claude-work", "")]
    [InlineData("work", "Claude")]
    public void An_account_names_its_app_unless_its_name_does(string name, string app)
    {
        var row = new AccountRow(new() { Provider = Provider.Claude, Name = name, DataDir = name, HomeDir = name }, true);
        row.ShowInPanel(namesApp: true, isCompact: false);
        Assert.Equal(app, row.PanelApp);
    }

    [Fact]
    public async Task The_panel_changes_nothing_in_the_rings()
    {
        var model = new MainModel(new DemoBackend(), () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        string Rings() => string.Join("\n", EdgeRings.Of(model).Select(r => $"{r.Spoken}|{r.State}|{r.Bar}|{r.Figure}|{r.Note}|{r.Shared}|{string.Join(";", r.Limits.Select(l => l.Spoken))}"));
        var before = Rings();
        Assert.Contains("Low", before);
        foreach (var size in Enum.GetValues<PanelSize>())
            foreach (var grouping in Enum.GetValues<PanelGrouping>())
            {
                (model.PanelSize, model.PanelGrouping) = (size, grouping);
                Assert.Equal(before, Rings());
            }
    }
}
