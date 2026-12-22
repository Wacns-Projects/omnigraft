using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>What only the real window can show: its boxes and what fits in it.</summary>
public sealed class TokensWindowTests
{
    private static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i))
            .SelectMany(c => c is T found ? Inside<T>(c).Prepend(found) : Inside<T>(c));

    /// On a thread with windows, which xUnit doesn't have.
    private static void OnWindowThread(Func<Task> action)
    {
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                try { await action(); }
                catch (Exception e) { problem = e; }
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)));
        if (problem is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(problem);
    }

    [Theory]
    [InlineData(440, 1)]
    [InlineData(680, 1)]
    [InlineData(860, 1)]
    [InlineData(1360, 2)]
    public void A_long_answer_about_updates_fits_beside_its_button(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new NoUpdates());
            await model.LoadAsync();
            var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            window.Width = width;
            await model.CheckForUpdateAsync(asked: true);
            await Task.Delay(300);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var root = (FrameworkElement)window.FindName("Root");
            Rect Box(FrameworkElement e) => e.TransformToAncestor(root).TransformBounds(new(0, 0, e.ActualWidth, e.ActualHeight));
            var text = (TextBlock)window.FindName("UpdateText");
            Assert.StartsWith("The connection", text.Text);
            var needed = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontFamily = text.FontFamily, TextWrapping = TextWrapping.Wrap };
            needed.Measure(new(text.ActualWidth, double.PositiveInfinity));
            Assert.InRange(needed.DesiredSize.Height, 1, text.ActualHeight + 1);
            var all = Inside<Button>(root).Where(b => b.IsVisible && b.Content is "_Settings" or "T_okens and cost" or "Check _now").Append<FrameworkElement>(text).Select(Box).ToList();
            Assert.Equal(4, all.Count);
            foreach (var one in all)
            {
                Assert.True(one.Left >= 0 && one.Right <= root.ActualWidth + 0.5 && one.Bottom <= root.ActualHeight + 0.5, $"{one} is outside {root.ActualWidth}x{root.ActualHeight}");
                Assert.DoesNotContain(all, other => other != one && Rect.Intersect(one, other) is { IsEmpty: false, Width: > 1, Height: > 1 });
            }
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(440, 1)]
    [InlineData(700, 1)]
    [InlineData(1100, 2)]
    public void Every_layout_keeps_its_buttons_inside_the_window(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new DemoBackend());
            await model.LoadAsync();
            await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
            var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            window.Width = width;
            foreach (var layout in Enum.GetValues<Layout>())
            foreach (var rings in new[] { false, true })
            {
                (model.Layout, model.Rings) = (layout, rings);
                await Task.Delay(100);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var list = (FrameworkElement)window.FindName("List");
                var shown = Inside<Button>(list).Where(b => b.IsVisible).ToList();
                Assert.True(shown.Count >= 14, $"{layout}: {shown.Count} buttons");
                Assert.Equal(layout == Layout.Lines ? 7 : layout == Layout.FoldPlenty ? 4 : 0, shown.Count - 14);
                Assert.All(shown, b => Assert.InRange(b.TransformToAncestor(list).TransformBounds(new(0, 0, b.ActualWidth, b.ActualHeight)).Right, 0, list.ActualWidth + 0.5));
                // Nothing in a card is cut off at its edge.
                if (layout == Layout.Cards)
                    foreach (var card in Inside<Border>(list).Where(b => b is { Name: "Line", IsVisible: true }))
                        Assert.All(Inside<TextBlock>(card).Where(t => t.IsVisible && t.ActualWidth > 0),
                            t => Assert.InRange(t.TransformToAncestor(card).TransformBounds(new(0, 0, t.ActualWidth, 1)).Right, 0, card.ActualWidth));
                // A bar has a name for screen readers, and a ring too.
                Assert.Equal(rings && layout is not Layout.Lines, Inside<Ring>(list).Any(r => r.IsVisible));
            }
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void Choosing_limits_keeps_a_name_on_closing_and_the_keyboard_on_an_arrow() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        var dialog = new LimitsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        async Task Settle() => await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Settle();
        // The first limit goes down and is then the last of its app.
        var down = Inside<Button>(dialog).First(b => b.Name == "DownButton");
        down.Focus();
        down.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Settle();
        Assert.Equal(["Weekly", "5-hour"], model.LimitChoices().Take(2).Select(c => c.Name));
        var focused = Assert.IsType<Button>(System.Windows.Input.FocusManager.GetFocusedElement(dialog));
        Assert.Equal(("UpButton", "5-hour"), (focused.Name, ((LimitLine)focused.DataContext).Name));
        var box = Inside<TextBox>(dialog).First();
        box.Focus();
        box.Text = "Week";
        dialog.Close();
        Assert.Equal("Week", model.LimitChoices()[0].Label);
        Assert.Contains(model.Groups[0].Rows[0].Limits, l => l.Name == "Week");
    });

    [Fact]
    public void Hiding_an_app_takes_its_accounts_out_of_the_choices_for_the_icon() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var window = new SettingsWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var icon = (ComboBox)window.FindName("TrayChoice");
        var before = icon.Items.Count;
        var claude = Inside<CheckBox>(window).Single(b => b.Content is "_Claude");
        claude.IsChecked = false;
        claude.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(before - 3, icon.Items.Count);
        Assert.Equal(model.TrayShows, icon.SelectedValue);
        window.Close();
    });

    private sealed class NoUpdates : DemoBackend, IBackend
    {
        Task<string?> IBackend.FindUpdate() => throw new GraftException(
            "The connection to GitHub was closed before it answered. Windows said: The remote party ended the connection without completing the handshake. Check your connection, then try again.");
    }

    [Fact]
    public void The_filter_keeps_its_choice_and_every_name_fits_a_narrow_window() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var all = backend.Accounts().ToList();
        var model = new TokensModel(backend, () => all, () => DateTimeOffset.Now, default);
        var window = new TokensWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        async Task Settle()
        {
            while (!model.CanCount) await Task.Delay(20);
            await Task.Delay(300);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        await Settle();
        var box = Inside<ComboBox>(window).Single(b => b.DisplayMemberPath == "Value");
        Assert.Equal("", box.SelectedValue);
        var work = all.First(a => a.Provider == Provider.Claude && !a.IsDefault);
        box.SelectedValue = $"{work.Provider}/{work.DataDir}";
        all[all.IndexOf(work)] = work with { Name = "renamed" };
        await model.CountAsync();
        await Settle();
        Assert.Equal($"{work.Provider}/{work.DataDir}", box.SelectedValue);
        Assert.Equal("Claude: renamed", ((KeyValuePair<string, string>)box.SelectedItem).Value);
        all.RemoveAll(a => a.DataDir == work.DataDir);
        await model.CountAsync();
        await Settle();
        Assert.Equal("", box.SelectedValue);

        window.MinWidth = 0;
        window.Width = 304; // Half of a small screen at the largest text size.
        await Settle();
        foreach (var text in Inside<TextBlock>(window).Where(t => t.IsVisible && t.Text.Length > 0))
        {
            var needs = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
            needs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (text.TextWrapping == TextWrapping.NoWrap) Assert.True(text.ActualWidth + 1 >= needs.DesiredSize.Width, $"“{text.Text}” is cut off");
        }
        window.Close();
    });
}
