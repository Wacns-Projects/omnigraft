using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>What only the real window can show: its boxes and what fits in it.</summary>
/// In one collection with the others that open windows in another text size, as that size is one for the whole app.
[Collection("Windows")]
public sealed partial class TokensWindowTests
{
    /// For the few that open no window.
    public TokensWindowTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    /// Or a picture made while the PC is locked would be empty. WPF looks at it once, before the first window.
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void DrawWithoutScreen() => AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable", true);

    internal static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i))
            .SelectMany(c => c is T found ? Inside<T>(c).Prepend(found) : Inside<T>(c));

    /// A desktop that nobody sees, so that the windows of the tests don't come up in front of somebody at work. It goes away with the tests.
    private static readonly Lazy<nint> Hidden = new(() => CreateDesktop("OmniGraftTests", 0, 0, 0, 0x10000000, 0));
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)] private static extern nint CreateDesktop(string name, nint device, nint mode, int flags, uint access, nint security);
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(nint desktop);

    /// A key by itself: WPF also looks at the PC's own keyboard, where somebody may be holding Shift.
    private static KeyEventArgs Pressed(System.Windows.Media.Visual on, Key key, RoutedEvent half)
    {
        SetKeyboardState(new byte[256]);
        return new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on)!, 0, key) { RoutedEvent = half };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] internal static extern bool SetKeyboardState(byte[] keys);

    /// On a thread with windows, which xUnit doesn't have.
    internal static void OnWindowThread(Func<Task> action, string? culture = null, int minutes = 1, bool isSeen = false)
    {
        Exception? problem = null;
        var done = new ManualResetEventSlim();
        Exception? shown = null;
        var thread = new Thread(() =>
        {
            try
            {
                // Before its first window, after which a thread can't move any more. .NET makes one of its own when a thread begins as STA, so it becomes that here.
                // A page of WebView2 is drawn by a program of its own, which can't reach the hidden desktop. Only GitHub's PC shows it.
                isSeen = (isSeen || Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") == "online") && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
                if (!isSeen && (Hidden.Value == 0 || !SetThreadDesktop(Hidden.Value))) throw new System.ComponentModel.Win32Exception();
                Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
                Thread.CurrentThread.SetApartmentState(ApartmentState.STA);
            }
            catch (Exception e)
            {
                shown = e;
                done.Set();
                return;
            }
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                try { await action(); }
                catch (Exception e) { problem = e; }
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
            Dispatcher.Run();
            done.Set();
            // It never ends. While a thread with windows ends, Windows' text input can still call WPF, and .NET then stops
            // the whole run (github.com/dotnet/wpf/issues/11785). Waiting this way still answers calls from other threads.
            new ManualResetEvent(false).WaitOne();
        }) { IsBackground = true };
        if (culture is not null) thread.CurrentCulture = new(culture);
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromMinutes(minutes)));
        if ((shown ?? problem) is { } failed) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
    }

    [Theory]
    [InlineData(440, 1)]
    [InlineData(680, 1)]
    [InlineData(800, 1)]
    [InlineData(860, 1)]
    [InlineData(930, 1)]
    [InlineData(1000, 1)]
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
            var all = Inside<ListBoxItem>(window.Menu).Concat<FrameworkElement>(Inside<Button>(window.Updates).Where(b => b.IsVisible)).Append(text).Append(window.PagePart).Select(Box).ToList();
            // The places of the menu, the button, the answer and the page.
            Assert.Equal(window.Menu.Items.Count + 3, all.Count);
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
                var list = window.Accounts.List;
                var shown = Inside<Button>(list).Where(b => b.IsVisible).ToList();
                // The two statements above the accounts are the same in every layout.
                Assert.Equal(2, shown.RemoveAll(b => b.DataContext is StripLine));
                Assert.Equal(1, shown.RemoveAll(b => b.Name == "BestOpen"));
                // Without the two of the offer to import, which is below the accounts.
                var count = shown.Count(b => b.DataContext is not MainModel);
                Assert.True(count >= 16, $"{layout}: {count} buttons");
                Assert.Equal(2, shown.Count - count);
                Assert.Equal(layout == Layout.Lines ? 8 : layout == Layout.FoldPlenty ? 5 : 0, count - 16);
                // In every layout, also where the account takes one line.
                var shared = Assert.Single(Inside<TextBlock>(list), t => t.IsVisible && t.Text == "Same account as “Default”.");
                Assert.InRange(shared.TransformToAncestor(list).TransformBounds(new(0, 0, shared.ActualWidth, 1)).Right, 1, list.ActualWidth + 0.5);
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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Listing_a_shared_account_once_is_a_choice_that_fits_the_settings(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new DemoBackend());
            await model.LoadAsync();
            await model.RefreshAsync();
            var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            window.Show();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var page = window.PageAs<SettingsPage>();
            page.Choose(page.Limits);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var content = (FrameworkElement)((ScrollViewer)window.FindName("Scroller")).Content;
            var box = Assert.Single(Inside<ComboBox>(content), b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("When entries use the same account"));
            var line = Assert.Single(Inside<SettingLine>(content), l => l.Content == box);
            var text = Assert.Single(Inside<TextBlock>(line), t => t.Text == "Antigravity and some sign-ins of Claude don’t say whose they are. Those are always listed apart.");
            Assert.InRange(text.TransformToAncestor(content).TransformBounds(new(0, 0, text.ActualWidth, 1)).Right, 1, content.ActualWidth + 0.5);
            Assert.True(text.ActualHeight > text.FontSize * 2);
            var laptop = model.Rows.Single(r => r.Name == "laptop");
            Assert.True(box.SelectedIndex == 0 && laptop.Limits.Count == 0);
            box.SelectedIndex = 1;
            Assert.Equal(2, laptop.Limits.Count);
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
        // The first limit goes down twice and is then the last of its app.
        for (var i = 0; i < 2; i++)
        {
            var down = Inside<Button>(dialog).Where(b => b.Name == "DownButton").ElementAt(i);
            down.Focus();
            down.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Settle();
        }
        Assert.Equal(["Weekly", "Fable weekly", "5-hour"], model.LimitChoices().Take(3).Select(c => c.Name));
        var focused = Assert.IsType<Button>(System.Windows.Input.FocusManager.GetFocusedElement(dialog));
        Assert.Equal(("UpButton", "5-hour"), (focused.Name, ((LimitLine)focused.DataContext).Name));
        var box = Inside<TextBox>(dialog).First();
        box.Focus();
        box.Text = "Week";
        dialog.Close();
        Assert.Equal("Week", model.LimitChoices()[0].Label);
        Assert.Contains(model.Groups[0].Rows[0].Limits, l => l.Name == "Week");
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_choice_of_sign_in_is_for_Claude_only_and_Save_stays_on_the_screen(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new DemoBackend());
            await model.LoadAsync();
            async Task<DetailsDialog> Show(AccountRow row)
            {
                var made = new DetailsDialog(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
                made.Show();
                // As small as a screen of 1366 by 768 with a taskbar.
                made.MaxHeight = Math.Min(made.MaxHeight, 720);
                await made.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                return made;
            }
            ComboBox Choice(DetailsDialog d) => (ComboBox)d.FindName("SourceChoice");

            var chatGpt = await Show(model.Rows.First(r => r.Account.Provider == Provider.ChatGpt));
            Assert.False(Choice(chatGpt).IsVisible);
            chatGpt.Close();

            var studio = model.Rows.Single(r => r.Name == "studio");
            var dialog = await Show(studio);
            var choice = Choice(dialog);
            Assert.True(choice.IsVisible && choice.IsEnabled);
            Assert.Equal("command", choice.SelectedValue);
            Assert.Equal("Read limits with", System.Windows.Automation.AutomationProperties.GetName(choice));
            Assert.StartsWith("Automatic uses", System.Windows.Automation.AutomationProperties.GetHelpText(choice));
            var checks = (CheckBox)dialog.FindName("ChecksUsage");
            // The command reads an account that is named, checks or not.
            checks.IsChecked = false;
            Assert.True(choice.IsEnabled);
            checks.IsChecked = true;
            var root = (FrameworkElement)dialog.FindName("Root");
            var save = (Button)dialog.FindName("Accept");
            Assert.InRange(save.TransformToAncestor(root).Transform(new(0, save.ActualHeight)).Y, 1, root.ActualHeight);
            Assert.InRange(dialog.ActualHeight, 1, 720);
            Assert.InRange(root.ActualHeight * scale, 1, 720);
            choice.SelectedIndex = 0;
            save.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Until(dialog, () => !dialog.IsVisible);
            Assert.Null(studio.Account.ReadFrom);
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_sign_in_is_named_in_a_folded_row_and_in_the_panel(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new DemoBackend()) { Layout = Layout.Lines };
            await model.LoadAsync();
            await model.RefreshAsync();
            var studio = model.Rows.Single(r => r.Name == "studio");
            Assert.True(studio.IsFolded);
            Assert.EndsWith(studio.ReadWith, studio.Spoken);
            var main = new MainWindow(model) { Left = -20_000, Top = 0, Width = 440 * scale, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            // The panel itself would move to the clock, on the screen of whoever runs this.
            var panel = new TrayPanel(model, () => { });
            var (inPanel, content) = ((FrameworkElement)panel.FindName("Root"), panel.Content);
            panel.Content = null;
            var host = new Window { Left = -20_000, Top = 0, Width = panel.Width, Resources = panel.Resources, DataContext = model, Content = content, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            foreach (var (window, root) in new[] { (main, (FrameworkElement)main.Accounts.List), (host, inPanel) })
            {
                window.Show();
                await Task.Delay(100);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                // Once: the other accounts are read the usual way.
                var text = Assert.Single(Inside<TextBlock>(root), t => t.IsVisible && t.Text.StartsWith("Read with"));
                Assert.Equal("Read with Claude Code’s sign-in.", text.Text);
                Assert.Single(Inside<TextBlock>(root), t => t.IsVisible && t.Text == "Same account as “Default”.");
                Assert.InRange(text.TransformToAncestor(root).TransformBounds(new(0, 0, text.ActualWidth, 1)).Right, 1, root.ActualWidth + 0.5);
                window.Close();
            }
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_limit_opens_with_all_that_is_known_and_a_refresh_answers_beside_its_button(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var (backend, clock) = (new FakeBackend { Left = 42 }, new Clock());
            var long1 = "A model with quite a long name that goes on";
            backend.Limits["work"] = [new("5-hour", 42, clock.Now.AddHours(3), TimeSpan.FromHours(5)), new("Weekly", 60, clock.Now.AddDays(3), TimeSpan.FromDays(7)),
                new(long1 + " weekly", 8, clock.Now.AddDays(3), TimeSpan.FromDays(7), Extra: true) { Covers = long1 }];
            var model = new MainModel(backend, () => clock.Now);
            await model.LoadAsync();
            await model.RefreshAsync();
            var row = model.Rows.Single(r => r.Name == "work");
            Assert.True(row.HasLimits);
            Assert.False(model.Rows.Single(r => r.Name == "new").HasLimits);
            var window = new LimitWindow(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            window.Show();
            // As small as a screen of 1366 by 768 with a taskbar.
            window.MaxHeight = Math.Min(window.MaxHeight, 720);
            T Find<T>(string name) => (T)window.FindName(name);
            var (box, lines, status, root, scroller) = (Find<ComboBox>("LimitBox"), Find<ItemsControl>("Lines"), Find<TextBlock>("Status"), Find<FrameworkElement>("Root"), Find<ScrollViewer>("Scroller"));
            async Task Settle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            string About(string name) => lines.Items.Cast<DetailLine>().SingleOrDefault(l => l.Name == name)?.Value ?? "";
            async Task Press()
            {
                Find<Button>("RefreshButton").RaiseEvent(new(ButtonBase.ClickEvent));
                for (var i = 0; i < 500 && (row.Reading || status.Text is "" or "Refreshing…"); i++) await Task.Delay(10);
                await Settle();
            }
            await Settle();
            // The one with the least left, but not one for a single model.
            Assert.Equal(("5-hour", 3), (box.SelectedValue, box.Items.Count));
            Assert.Equal("42% left, 58% used", About("Left and used"));
            Assert.Equal("", status.Text);

            box.SelectedIndex = 2;
            await Settle();
            Assert.Equal("Only " + long1, About("Covers"));
            Assert.Equal("Covers: Only " + long1, lines.Items.Cast<DetailLine>().Single(l => l.Name == "Covers").ToString());
            var content = (FrameworkElement)scroller.Content;
            Assert.All(Inside<TextBlock>(content).Where(t => t.IsVisible && t.ActualWidth > 0),
                t => Assert.InRange(t.TransformToAncestor(content).TransformBounds(new(0, 0, t.ActualWidth, 1)).Right, 1, content.ActualWidth + 0.5));
            var close = Inside<Button>(root).Single(b => b.IsCancel);
            Assert.InRange(close.TransformToAncestor(root).Transform(new(0, close.ActualHeight)).Y, 1, root.ActualHeight);
            Assert.InRange(window.ActualHeight, 1, 720);
            // Lines that don't all fit are reached with the arrow keys.
            Assert.True(scroller.Focusable);

            // Too soon, and it doesn't ask the service.
            var reads = backend.Reads.Count;
            await Press();
            Assert.Equal(("Checked less than a minute ago. Try again shortly.", reads), (status.Text, backend.Reads.Count));
            clock.Now = clock.Now.AddMinutes(2);
            model.ShowUsage();
            Assert.Equal("", status.Text);
            backend.Limits["work"][2] = backend.Limits["work"][2] with { Remaining = 5 };
            var (items, shownLines) = (box.ItemsSource, lines.ItemsSource);
            await Press();
            Assert.StartsWith("Updated ", status.Text);
            Assert.Equal((reads + 1, "5% left, 95% used"), (backend.Reads.Count, About("Left and used")));
            // The choices are the same, and new ones would close an open box.
            Assert.Same(items, box.ItemsSource);
            Assert.NotSame(shownLines, lines.ItemsSource);
            shownLines = lines.ItemsSource;
            model.ShowUsage();
            Assert.Same(shownLines, lines.ItemsSource);

            // A reading that fails says why, and stays there.
            clock.Now = clock.Now.AddMinutes(2);
            backend.UsageProblem = new GraftException("Claude didn’t answer.");
            await Press();
            Assert.EndsWith("Claude didn’t answer.", status.Text);
            Assert.Equal("", About("Pace"));

            // The limit is gone, and the others can still be chosen.
            clock.Now = clock.Now.AddMinutes(2);
            backend.UsageProblem = null;
            backend.Limits["work"].RemoveAt(2);
            await Press();
            var gone = Find<TextBlock>("Gone");
            Assert.True(gone.IsVisible && !lines.IsVisible);
            Assert.StartsWith("There are no figures for this limit now.", gone.Text);
            box.SelectedIndex = 1;
            await Settle();
            Assert.True(!gone.IsVisible && lines.IsVisible);
            Assert.Equal("60% left, 40% used", About("Left and used"));

            window.Close();
            var last = lines.ItemsSource;
            clock.Now = clock.Now.AddHours(1);
            model.ShowUsage();
            Assert.Same(last, lines.ItemsSource);
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_history_of_a_limit_is_drawn_exported_and_cleared_beside_its_buttons(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        var file = Path.GetTempFileName();
        try
        {
            var (backend, clock) = (new FakeBackend { Source = LimitSource.App, Organisation = "A", Left = 42 }, new Clock());
            backend.History["work"] = [new(clock.Now.AddDays(-3), "5-hour", 7, clock.Now.AddDays(-2.9), "app", "A"), new(clock.Now.AddHours(-3), "5-hour", 30, clock.Now.AddHours(-1), "app", "A"),
                new(clock.Now.AddHours(-2), "5-hour", 1, clock.Now.AddHours(-1), "app", "B")];
            var model = new MainModel(backend, () => clock.Now);
            await model.LoadAsync();
            await model.RefreshAsync();
            var row = model.Rows.Single(r => r.Name == "work");
            var window = new LimitWindow(null, model, row, "5-hour") { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            window.Show();
            window.MaxHeight = Math.Min(window.MaxHeight, 720);
            T Find<T>(string name) => (T)window.FindName(name);
            var (chart, summary, status, period) = (Find<LimitChart>("Chart"), Find<TextBlock>("Summary"), Find<TextBlock>("HistoryStatus"), Find<ComboBox>("PeriodBox"));
            async Task Until(Func<bool> done)
            {
                for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
                Assert.True(done());
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            void Press(string name) => Find<Button>(name).RaiseEvent(new(ButtonBase.ClickEvent));
            await Until(() => summary.Text.StartsWith("Least: 30% left"));
            Assert.Equal(1, period.SelectedValue);
            Assert.True(chart.IsVisible && chart.ActualWidth > 100);
            Assert.Equal("Chart of past limits. " + summary.Text, AutomationProperties.GetName(chart));
            Assert.Equal(Visibility.Collapsed, Find<TextBlock>("Whose").Visibility);

            period.SelectedValue = 7;
            Assert.StartsWith("Least: 7% left", summary.Text);
            // The person's choice holds for the next limit too.
            Find<ComboBox>("LimitBox").SelectedValue = "weekly";
            Assert.Equal((7, "Least: 60% left"), (period.SelectedValue, summary.Text[..15]));
            Find<ComboBox>("LimitBox").SelectedValue = "5-hour";

            window.ChooseFile = () => null;
            Press("ExportButton");
            Assert.Equal("", status.Text);
            window.ChooseFile = () => file;
            Press("ExportButton");
            await Until(() => status.Text == "Saved.");
            // Those of the other person are left out, and a file that begins with letters is what Excel opens.
            var lines = await File.ReadAllLinesAsync(file);
            Assert.Equal(5, lines.Length);
            Assert.DoesNotContain(lines, l => l.Contains(",1,"));
            window.ChooseFile = () => Path.Combine(file, "no-folder.csv");
            Press("ExportButton");
            await Until(() => status.Text.StartsWith("The file couldn’t be saved."));
            var content = (FrameworkElement)Find<ScrollViewer>("Scroller").Content;
            foreach (var part in Inside<FrameworkElement>(content).Where(e => e is TextBlock or Button or LimitChart && e.IsVisible && e.ActualWidth > 0))
                Assert.InRange(part.TransformToAncestor(content).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, content.ActualWidth + 0.5);
            Assert.InRange(window.ActualHeight, 1, 720);

            var question = "";
            window.Confirm = text => { question = text; return false; };
            Press("ClearButton");
            Assert.Contains("work", question);
            Assert.NotEmpty(backend.History["work"]);
            window.Confirm = _ => true;
            Press("ClearButton");
            await Until(() => summary.Text.StartsWith("No history yet."));
            Assert.Equal(("History cleared.", false), (status.Text, backend.History.ContainsKey("work")));
            Assert.False(chart.IsVisible || Find<Button>("ExportButton").IsEnabled);
            Assert.True(Find<Button>("ClearButton").IsEnabled);

            // A new reading shows by itself, and one that names nobody says so.
            (backend.Source, backend.Organisation) = (LimitSource.Command, null);
            clock.Now = clock.Now.AddMinutes(2);
            await model.RefreshAsync(asked: true);
            await Until(() => summary.Text.StartsWith("Least: 42% left"));
            Assert.Equal(("", Visibility.Visible), (status.Text, Find<TextBlock>("Whose").Visibility));
            window.Close();
        }
        finally { TextSize.Scale = before; File.Delete(file); }
    });

    [Fact]
    public void The_history_of_somebody_else_goes_before_the_new_one_is_read() => OnWindowThread(async () =>
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.App, Organisation = "A", Left = 42 }, new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var window = new LimitWindow(null, model, model.Rows.Single(r => r.Name == "work"), "5-hour") { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        var (summary, export) = ((TextBlock)window.FindName("Summary"), (Button)window.FindName("ExportButton"));
        async Task Until(Func<bool> done)
        {
            for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
            Assert.True(done());
        }
        await Until(() => summary.Text.StartsWith("Least: 42% left") && export.IsEnabled);

        backend.HistoryReady.Reset();
        (backend.Organisation, backend.Left) = ("B", 90);
        clock.Now = clock.Now.AddMinutes(2);
        await model.RefreshAsync(asked: true);
        try { Assert.Equal((false, false), (summary.Text.Contains("42%"), export.IsEnabled)); }
        finally { backend.HistoryReady.Set(); }
        await Until(() => summary.Text.StartsWith("Least: 90% left") && export.IsEnabled);
        window.Close();
    });

    [Fact]
    public void A_window_that_grows_with_its_history_stays_on_the_screen() => OnWindowThread(async () =>
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.App, Organisation = "A" }, new Clock());
        backend.History["work"] = [.. Enumerable.Range(1, 40).Reverse().Select(i => new LimitReading(clock.Now.AddHours(-6 * i), "5-hour", 50, clock.Now.AddHours(-6 * i + 1), "app", "A"))];
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var window = new LimitWindow(null, model, model.Rows.Single(r => r.Name == "work"), "5-hour") { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        var source = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(window);
        var bottom = source.CompositionTarget.TransformFromDevice.Transform(new Point(0, System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea.Bottom)).Y;
        // Its end is where the screen ends, and the history isn't there yet.
        window.Top = bottom - window.ActualHeight;
        var (top, height) = (window.Top, window.ActualHeight);
        ((ComboBox)window.FindName("PeriodBox")).SelectedValue = 30;
        var spans = (ItemsControl)window.FindName("Spans");
        for (var i = 0; i < 1000 && !(spans.Items.Count > 0 && window.ActualHeight > height && window.Top < top); i++) await Task.Delay(10);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(window.ActualHeight > height && window.Top < top);
        Assert.InRange(window.Top + window.ActualHeight, 1, bottom + 1);
        window.Close();
    });

    [Fact]
    public void A_removed_account_shows_no_limits_and_is_not_read_again() => OnWindowThread(async () =>
    {
        var (backend, clock) = (new FakeBackend(), new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var row = model.Rows.Single(r => r.Name == "work");
        var window = new LimitWindow(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        T Find<T>(string name) => (T)window.FindName(name);
        Assert.True(Find<ItemsControl>("Lines").IsVisible);
        // As the omnigraft command does it.
        backend.Hidden = "work";
        await model.LoadAsync();
        Assert.Equal(("This account is no longer in the list.", false), (Find<TextBlock>("Gone").Text, Find<ItemsControl>("Lines").IsVisible));
        Assert.False(Find<Button>("RefreshButton").IsEnabled || Find<ComboBox>("LimitBox").IsEnabled);
        clock.Now = clock.Now.AddMinutes(2);
        var reads = backend.Reads.Count;
        // F5 comes here without the button.
        await model.RefreshOneAsync(row);
        Assert.Equal((reads, ""), (backend.Reads.Count, row.Asked));
        window.Close();
    });

    [Fact]
    public void A_pinned_limit_opens_first_and_one_that_is_named_before_it() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.RefreshAsync();
        model.SaveLimitChoices(model.LimitChoices().Select(c => c with { Pinned = c.Name == "5-hour", Label = c.Name == "5-hour" ? "short" : "" }));
        var row = model.Rows.First();
        ComboBox Box(string? limit) => (ComboBox)new LimitWindow(null, model, row, limit).FindName("LimitBox");
        Assert.Equal(("5-hour", "Short"), (Box(null).SelectedValue, ((KeyValuePair<string, string>)Box(null).SelectedItem).Value));
        Assert.Equal("Fable weekly", Box("Fable weekly").SelectedValue);
    });

    [Fact]
    public void An_update_of_Claude_is_answered_under_its_heading() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.PollAsync();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        async Task<string> Buttons()
        {
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            return string.Join(",", Inside<Button>(window).Where(b => b.IsVisible && b.Content is "Open again" or "Close it" or "Keep it").Where(b => b.IsVisible).Select(b => b.Content));
        }
        void Click(string name) => Inside<Button>(window).Single(b => b.IsVisible && b.Content is string text && text == name).RaiseEvent(new(ButtonBase.ClickEvent));
        bool Says(string text) => Inside<TextBlock>(window).Any(t => t.IsVisible && t.Text == text);
        Assert.Equal("", await Buttons());
        var (main, work, studio) = (model.Rows.First().Account, model.Rows.ElementAt(1).Account, model.Rows.ElementAt(2).Account);
        model.ClaudeUpdates.Show(new(19, 56994, 1, 0), [work], [], new(main, new(1, model.Now, null)));
        Assert.Equal("Close it,Keep it", await Buttons());
        Assert.True(Says("Claude updated itself to 19.56994.1. “work” is open again. Your main Claude opened too."));
        Click("Keep it");
        Assert.Equal("", await Buttons());
        Assert.True(Says("Claude updated itself to 19.56994.1. “work” is open again."));
        model.ClaudeUpdates.Show(new(19, 56994, 1, 0), [], [studio], null);
        Assert.Equal("Open again", await Buttons());
        Assert.True(Says("Claude updated itself and closed “studio”."));
        window.Close();

        var settings = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        settings.Show();
        settings.PageAs<SettingsPage>().Choose(settings.PageAs<SettingsPage>().AccountsAndFiles);
        await settings.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var choice = Inside<CheckBox>(settings).Single(b => AutomationProperties.GetName(b) == "Open my accounts again when an update closed them");
        Assert.True(choice.IsChecked);
        choice.IsChecked = false;
        Assert.False(model.Settings.ReopenAfterUpdate);
        settings.Close();
    });

    [Fact]
    public void An_update_of_Claude_is_read_out_once() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.PollAsync();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        var read = new List<string>();
        // Windows of other tests have threads of their own.
        void Count(UIElement text) { if (text.Dispatcher == window.Dispatcher && text is TextBlock { Text: var said } && said.StartsWith("Claude updated")) read.Add(said); }
        async Task Idle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        MainWindow.Announced += Count;
        try
        {
            void Tell() => model.ClaudeUpdates.Show(new(19, 56994, 1, 0), [], [model.Rows.ElementAt(2).Account], null);
            await Idle();
            Tell();
            await Idle();
            Assert.Single(read);
            // As every minute.
            for (var i = 0; i < 2; i++) { model.ShowUsage(); await Idle(); }
            Assert.Single(read);
            // The next update may do the same.
            model.ClaudeUpdates.Show(new(19, 56994, 1, 0), [], [], null);
            await Idle();
            Tell();
            await Idle();
            Assert.Equal(2, read.Count);
        }
        finally { MainWindow.Announced -= Count; window.Close(); }
    });

    [Fact]
    public void Hiding_an_app_takes_its_accounts_out_of_the_choices_for_the_icon() => OnWindowThread(async () =>
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var icon = (ComboBox)window.FindName("TrayChoice");
        var before = icon.Items.Count;
        var claude = Inside<CheckBox>(window).Single(b => AutomationProperties.GetName(b) == "Show Claude");
        claude.IsChecked = false;
        claude.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(before - 3, icon.Items.Count);
        Assert.Equal(model.TrayShows, icon.SelectedValue);
        window.Close();
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Pinning_a_limit_moves_its_line_and_keeps_the_keyboard_on_the_pin(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new DemoBackend());
            await model.LoadAsync();
            await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
            var dialog = new LimitsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
            dialog.Show();
            async Task Settle() => await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            List<LimitLine> Lines() => Inside<CheckBox>(dialog).Select(b => (LimitLine)b.DataContext).ToList();
            async Task Toggle(int line)
            {
                await Settle();
                // As a screen reader does it, which is no click.
                var pin = Inside<ToggleButton>(dialog).Where(b => b.Name == "PinButton").ElementAt(line);
                var name = AutomationProperties.GetName(pin);
                ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(pin)).Toggle();
                await Settle();
                var focused = Assert.IsType<ToggleButton>(FocusManager.GetFocusedElement(dialog));
                Assert.Equal(name, AutomationProperties.GetName(focused));
                Assert.Equal(((LimitLine)focused.DataContext).Pinned, focused.IsChecked);
            }
            await Toggle(1);
            var lines = Lines();
            Assert.Equal(["Weekly", "5-hour"], lines.Take(2).Select(l => l.Name));
            Assert.Equal((true, "Claude", ""), (lines[0].Pinned, lines[0].Heading, lines[1].Heading));
            // Neither can pass the other, which would put a pinned one below.
            Assert.False(lines[0].CanGoUp || lines[0].CanGoDown || lines[1].CanGoUp);
            Assert.Equal("Weekly", model.Groups[0].Rows[0].Limits[0].Name);
            Assert.Equal(lines.Select(l => l.Choice), model.LimitChoices());
            // A second one goes below the first, and the first one below it when it is let go.
            await Toggle(1);
            Assert.Equal(["Weekly", "5-hour"], Lines().Take(2).Select(l => l.Name));
            await Toggle(0);
            Assert.Equal(["5-hour", "Weekly"], Lines().Take(2).Select(l => l.Name));
            Assert.Equal([true, false], model.LimitChoices().Take(2).Select(c => c.Pinned));

            var list = (FrameworkElement)dialog.FindName("List");
            Rect Place(FrameworkElement e) => e.TransformToAncestor(list).TransformBounds(new(0, 0, e.ActualWidth, e.ActualHeight));
            Assert.All(Inside<ButtonBase>(list).Where(b => b.Name.EndsWith("Button")), b => Assert.InRange(Place(b).Right, 1, list.ActualWidth + 0.5));
            Assert.All(Inside<CheckBox>(list), b => Assert.True(b.ActualWidth >= 100, $"{b.ActualWidth}"));
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Moving_an_app_keeps_the_keyboard_on_an_arrow_and_every_arrow_fits(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new MainModel(new DemoBackend());
            await model.LoadAsync();
            var window = new PageWindow(new SettingsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            var list = (ItemsControl)window.FindName("AppList");
            async Task<(string Arrow, string App)> Press(string arrow, int line)
            {
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var button = Inside<Button>(list).Where(b => b.Name == arrow).ElementAt(line);
                button.Focus();
                button.RaiseEvent(new(ButtonBase.ClickEvent));
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var focused = Assert.IsType<Button>(FocusManager.GetFocusedElement(window));
                Assert.True(focused.IsEnabled);
                return (focused.Name, AutomationProperties.GetName(focused));
            }
            Assert.Equal(("DownButton", "Move Claude down"), await Press("DownButton", 0));
            Assert.Equal(("DownButton", "Move Claude down"), await Press("DownButton", 1));
            Assert.Equal(("DownButton", "Move Claude down"), await Press("DownButton", 2));
            // It is now the last one, so that arrow is off.
            Assert.Equal(("UpButton", "Move Claude up"), await Press("DownButton", 3));
            Assert.Equal([Provider.ChatGpt, Provider.Antigravity, Provider.Kimi, Provider.Grok, Provider.Claude], model.Settings.AppOrder);
            Assert.Equal(["Show ChatGPT", "Show Antigravity", "Show Kimi", "Show Grok", "Show Claude"], Inside<CheckBox>(list).Select(AutomationProperties.GetName));
            Assert.Equal(["C_hatGPT", "Antigra_vity", "Ki_mi", "_Grok", "_Claude"], Inside<AccessText>(list).Select(t => t.Text));
            Assert.StartsWith("ChatGPT", ((Choice<string>)((ComboBox)window.FindName("TrayChoice")).Items[3]).Value);
            Assert.All(Inside<Button>(list), b => Assert.InRange(b.TransformToAncestor(list).TransformBounds(new(0, 0, b.ActualWidth, b.ActualHeight)).Right, 1, list.ActualWidth + 0.5));
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    private sealed class NoUpdates : DemoBackend, IBackend
    {
        Task<string?> IBackend.FindUpdate(bool withTests) => throw new GraftException(
            "The connection to GitHub was closed before it answered. Windows said: The remote party ended the connection without completing the handshake. Check your connection, then try again.");
    }

    [Fact]
    public void The_filter_keeps_its_choice_and_every_name_fits_a_narrow_window() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var all = backend.Accounts().ToList();
        var model = new TokensModel(backend, () => all, () => DateTimeOffset.Now, default);
        var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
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
        foreach (var tab in new[] { "OverviewTab", "PlansTab", "LimitsTab", "ActivityTab" })
        {
            await Choose(window, tab);
            await Settle();
            foreach (var text in Inside<TextBlock>(window).Where(t => t.IsVisible && t.Text.Length > 0))
            {
                var needs = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
                needs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (text.TextWrapping == TextWrapping.NoWrap) Assert.True(text.ActualWidth + 1 >= needs.DesiredSize.Width, $"“{text.Text}” is cut off");
            }
        }
        window.Close();
    });

    [Theory]
    [InlineData(304, 1)]
    [InlineData(580, 2)]
    [InlineData(920, 2)]
    public void A_chat_opens_and_closes_with_the_keyboard_and_fits(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new DemoBackend();
            var all = backend.Accounts().ToList();
            var model = new TokensModel(backend, () => all, () => DateTimeOffset.Now, default) { Split = SplitBy.Chat };
            var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MinWidth = 0, Width = width };
            window.Show();
            async Task Settle()
            {
                while (!model.CanCount) await Task.Delay(20);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            async Task Until(Func<bool> done) { while (!done()) await Task.Delay(20); await Settle(); }
            await Settle();
            var (back, split) = ((Button)window.FindName("BackButton"), (ListBoxItem)((ListBox)window.FindName("SplitChoice")).SelectedItem);
            IInputElement Focused() => FocusManager.GetFocusedElement(window);
            string Chat() => ((TokenLine)Assert.IsType<Hyperlink>(Focused()).DataContext).Chat;
            List<Hyperlink> Links() => Inside<TextBlock>(window).Where(t => t is { Name: "Linked", IsVisible: true }).Select(t => t.Inlines.OfType<Hyperlink>().Single()).ToList();
            var links = Links();
            // The first few, and all of them when asked for.
            var many = (Button)window.FindName("ManyButton");
            Assert.Equal((TokensModel.FewLines, true), (links.Count, model.Lines.Count > links.Count));
            many.Focus();
            many.RaiseEvent(new(ButtonBase.ClickEvent));
            await Settle();
            Assert.Equal((many, "S_how fewer"), (Focused(), many.Content));
            links = Links();
            Assert.Equal(model.Lines.Count, links.Count);
            Assert.All(links, l => Assert.True(l.Focusable && KeyboardNavigation.GetIsTabStop(l)));
            Assert.StartsWith("Show the replies of ", System.Windows.Automation.AutomationProperties.GetName(links[2]));

            // Tab goes from the box to the first chat.
            split.Focus();
            split.MoveFocus(new(FocusNavigationDirection.Next));
            Assert.Same(links[0], Focused());

            var chosen = model.Lines[2].Chat;
            links[2].Focus();
            links[2].RaiseEvent(Pressed(window, Key.Enter, Keyboard.KeyDownEvent));
            await Until(() => model.InChat);
            Assert.Equal((back, true, false), (Focused(), back.IsVisible, split.IsVisible));
            Assert.Equal(12, model.Lines.Count);
            // A reply has nothing to open, so Tab passes it by.
            back.MoveFocus(new(FocusNavigationDirection.Next));
            Assert.IsNotType<Hyperlink>(Focused());
            back.Focus();

            // Every word of it fits the width.
            var root = (FrameworkElement)window.FindName("Root");
            foreach (var text in Inside<TextBlock>(window).Where(t => t.IsVisible && t.Text.Length > 0))
            {
                var needs = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
                needs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (text.TextWrapping == TextWrapping.NoWrap) Assert.True(text.ActualWidth + 1 >= needs.DesiredSize.Width, $"“{text.Text}” is cut off");
                Assert.InRange(text.TransformToAncestor(root).TransformBounds(new(0, 0, text.ActualWidth, 1)).Right, 0, root.ActualWidth);
            }

            // A renamed account and a new count leave it open.
            var at = all.FindIndex(a => a.Provider == Provider.Claude && !a.IsDefault);
            all[at] = all[at] with { Name = "renamed" };
            await model.CountAsync();
            await Settle();
            Assert.Equal((true, back), (model.InChat, Focused()));

            back.RaiseEvent(new(ButtonBase.ClickEvent));
            await Until(() => model.IsSplit);
            Assert.Equal(chosen, Chat());
            // New lines take the place of the old ones, and the keyboard stays on the same chat.
            var old = Focused();
            await model.CountAsync();
            await Settle();
            Assert.NotSame(old, Focused());
            Assert.Equal(chosen, Chat());

            // Gone while it was open, so there is no link to go back to.
            all[at] = all[at] with { Name = "work" };
            await model.CountAsync();
            model.Account = $"{all[at].Provider}/{all[at].DataDir}";
            await Until(() => model.HasUse && model.Lines.All(l => l.Detail.EndsWith("Claude: work")));
            var gone = model.Lines[0];
            Links().Single(l => ((TokenLine)l.DataContext).Chat == gone.Chat).DoClick();
            await Until(() => model.InChat);
            Assert.Same(back, Focused());
            all.RemoveAt(at);
            await model.CountAsync();
            await Settle();
            Assert.Equal((true, split), (model.IsSplit, Focused()));
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    /// What a click on a window does. Activate() works only while Windows lets the tests come to the front.
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SetActiveWindow(nint window);

    [Fact]
    public void A_count_keeps_the_place_in_the_window_without_bringing_it_in_front() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var all = backend.Accounts().ToList();
        var model = new TokensModel(backend, () => all, () => DateTimeOffset.Now, default) { Split = SplitBy.Chat };
        var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        var search = new TextBox();
        var other = new Window { Content = search, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        other.Show();
        async Task Settle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        async Task Until(Func<bool> done) { while (!done()) await Task.Delay(20); await Settle(); }
        await Until(() => model.CanCount);
        Hyperlink Link(int line) => Inside<TextBlock>(window).Where(t => t is { Name: "Linked", IsVisible: true }).ElementAt(line).Inlines.OfType<Hyperlink>().Single();
        void InOther() => Assert.Equal((false, search), (window.IsActive, Keyboard.FocusedElement));

        static void Use(Window one) => SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(one).Handle);

        // The new link of the same chat waits for the window to be used again.
        var (old, chat) = (Link(2), model.Lines[2].Chat);
        old.Focus();
        Assert.True(window.IsActive);
        search.Focus();
        InOther();
        await model.CountAsync();
        await Settle();
        InOther();
        Use(window);
        await Settle();
        var now = Assert.IsType<Hyperlink>(Keyboard.FocusedElement);
        Assert.NotSame(old, now);
        Assert.Equal(chat, ((TokenLine)now.DataContext).Chat);

        // A place chosen meanwhile is left alone.
        search.Focus();
        await model.CountAsync();
        await Settle();
        ((UIElement)window.FindName("SplitChoice")).Focus();
        await Settle();
        Assert.Same(((ListBox)window.FindName("SplitChoice")).SelectedItem, Keyboard.FocusedElement);
        now = Link(2);
        now.Focus();

        // So does the button, and what is left when its chat is gone.
        now.DoClick();
        search.Focus();
        await Until(() => model.InChat);
        InOther();
        Use(window);
        await Settle();
        Assert.Same(window.FindName("BackButton"), Keyboard.FocusedElement);
        search.Focus();
        all.RemoveAll(a => chat.StartsWith($"{a.Provider}/{a.DataDir}/"));
        await model.CountAsync();
        await Until(() => model.IsSplit);
        InOther();
        Use(window);
        await Settle();
        Assert.Same(((ListBox)window.FindName("SplitChoice")).SelectedItem, Keyboard.FocusedElement);
        other.Close();
        window.Close();
    });

    [Fact]
    public void A_count_that_begins_by_itself_gives_the_keyboard_back() => OnWindowThread(async () =>
    {
        var (backend, start) = (new HeldUp(), DateTimeOffset.Now.AddHours(-1));
        var account = Account.Default(Provider.Claude);
        var model = new TokensModel(backend, () => [account], () => DateTimeOffset.Now, default, () => [new(account, "5-hour", start, start.AddHours(5))]);
        var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        var search = new TextBox();
        var other = new Window { Content = search, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        other.Show();
        async Task Settle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        while (!model.CanCount) await Task.Delay(20);
        await Settle();
        var button = (Button)window.FindName("RefreshButton");
        static void Use(Window one) => SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(one).Handle);

        async Task Count(Action meanwhile)
        {
            Use(window);
            button.Focus();
            await Settle();
            Assert.Same(button, Keyboard.FocusedElement);
            // The limit has reset.
            (backend.Gate, start) = (new(false), DateTimeOffset.Now);
            var counting = model.LookAgainAsync();
            await Settle();
            Assert.Equal((false, false), (model.CanCount, button.IsKeyboardFocused));
            meanwhile();
            await Settle();
            backend.Gate.Set();
            await counting;
            await Settle();
        }
        await Count(() => { });
        Assert.Same(button, Keyboard.FocusedElement);

        // A place chosen meanwhile is left alone, and so is another window until this one is used again.
        await Count(() => ((UIElement)window.FindName("FilterButton")).Focus());
        Assert.Same(window.FindName("FilterButton"), Keyboard.FocusedElement);
        await Count(() => search.Focus());
        Assert.Equal((false, search), (window.IsActive, Keyboard.FocusedElement));
        Use(window);
        await Settle();
        Assert.Same(button, Keyboard.FocusedElement);
        other.Close();
        window.Close();
    });

    private sealed class HeldUp : DemoBackend, IBackend
    {
        public ManualResetEventSlim Gate { get; set; } = new(true);
        TokenCount IBackend.CountTokens(Account account, IProgress<double> progress, CancellationToken cancel)
        {
            Gate.Wait(TimeSpan.FromSeconds(30), cancel);
            return CountTokens(account, progress, cancel);
        }
    }

    [Fact]
    public void The_place_is_found_among_lines_that_were_not_drawn_yet() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default) { Split = SplitBy.Chat };
        var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        while (!model.CanCount) await Task.Delay(20);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var chat = model.Lines[2].Chat;
        Inside<TextBlock>(window).Where(t => t is { Name: "Linked", IsVisible: true }).ElementAt(2).Inlines.OfType<Hyperlink>().Single().Focus();
        var (list, undrawn) = ((ItemsControl)window.FindName("List"), 0);
        // Comes after the list took the new lines and before Windows draws them.
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not "" || list.ItemContainerGenerator.ContainerFromIndex(2) is not { } row || VisualTreeHelper.GetChildrenCount(row) > 0) return;
            undrawn++;
            window.PageAs<TokensPage>().FindPlace();
            Assert.Equal(chat, ((TokenLine)Assert.IsType<Hyperlink>(FocusManager.GetFocusedElement(window)).DataContext).Chat);
        };
        await model.CountAsync();
        Assert.True(undrawn > 0);
        window.Close();
    });

    [Theory]
    [InlineData(304, 1, 0)]
    [InlineData(580, 2, 0)]
    [InlineData(580, 2, 250)] // Less room for the calendar, above the box and below it.
    public void Own_dates_can_be_typed_or_picked_and_fit_a_narrow_window(double width, double scale, double top) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new DemoBackend();
            var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
            var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = top, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MinWidth = 0, Width = width };
#pragma warning disable WPF0001 // The calendar of the app's own look is larger.
            window.ThemeMode = ThemeMode.Light;
#pragma warning restore WPF0001
            window.Show();
            async Task Settle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            while (!model.CanCount) await Task.Delay(20);
            await Settle();
            var (first, last) = ((DatePicker)window.FindName("FirstDay"), (DatePicker)window.FindName("LastDay"));
            Assert.False(first.IsVisible);
            Inside<ComboBox>(window).First().SelectedValue = Period.Own;
            await Settle();
            var today = DateTime.Today;
            Assert.Equal((true, today.AddDays(-29), today), (first.IsVisible, first.SelectedDate, last.SelectedDate));

            async Task Type(DatePicker into, string text)
            {
                var box = Inside<DatePickerTextBox>(into).Single();
                Assert.Equal(System.Windows.Automation.AutomationProperties.GetName(into), System.Windows.Automation.AutomationProperties.GetName(box));
                box.Text = text;
                box.RaiseEvent(Pressed(box, Key.Enter, Keyboard.KeyDownEvent));
                await Settle();
            }
            var answer = (TextBlock)window.FindName("DateText");
            await Type(last, "soon");
            Assert.Equal((today, true), (last.SelectedDate, answer.IsVisible));
            Assert.StartsWith("“soon” isn’t a date.", answer.Text);
            await Type(last, "");
            Assert.Equal((today, today.ToString("d")), (last.SelectedDate, last.Text));
            await Type(last, today.AddDays(-40).ToString("d"));
            Assert.Equal((today.AddDays(-40), "The first day must not be after the last day."), (model.OwnTo, answer.Text));

            var root = (FrameworkElement)window.FindName("Root");
            Rect Box(FrameworkElement e, FrameworkElement of) => e.TransformToAncestor(of).TransformBounds(new(0, 0, e.ActualWidth, e.ActualHeight));
            foreach (var one in new FrameworkElement[] { first, last, answer }) Assert.InRange(Box(one, root).Right, 0, root.ActualWidth);
            // The calendar grows with the text, and all of its weeks fit in the popup.
            first.IsDropDownOpen = true;
            await Settle();
            var calendar = Inside<Calendar>(((Popup)first.Template.FindName("PART_Popup", first)).Child is { } child ? (Visual)VisualTreeHelper.GetParent(child) : first).Single();
            var popup = (FrameworkElement)PresentationSource.FromVisual(calendar).RootVisual;
            var height = Box(calendar, popup).Height;
            Assert.All(Inside<CalendarDayButton>(calendar), d => Assert.InRange(Box(d, calendar).Bottom, 1, calendar.ActualHeight));
            Assert.InRange(height, Math.Min(calendar.ActualHeight * scale, SystemParameters.WorkArea.Height * 0.4) - 1, popup.ActualHeight + 1);
            // Escape puts the calendar away and leaves the window open.
            var day = Inside<CalendarDayButton>(calendar).First();
            foreach (var pressed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
            {
                var escape = Pressed(day, Key.Escape, pressed);
                day.RaiseEvent(escape);
                if (escape.Handled) break;
            }
            await Settle();
            Assert.Equal((false, true), (first.IsDropDownOpen, window.IsVisible));

            first.SelectedDate = today.AddDays(-45);
            await Settle();
            Assert.False(answer.IsVisible);
            while (model.Bars.Count != 6) await Task.Delay(20);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(304, 1)]
    [InlineData(460, 1)]
    [InlineData(580, 2)]
    [InlineData(920, 2)]
    public void Every_day_of_the_calendar_is_in_sight_and_in_reach_of_the_keyboard(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var (backend, time) = (new DemoBackend(), DateTimeOffset.Now);
            var model = new TokensModel(backend, backend.Accounts, () => time, default);
            var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MinWidth = 0, Width = width, Height = 360 * scale };
            window.Show();
            async Task Settle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            while (!model.CanCount) await Task.Delay(20);
            await Settle();
            var (calendar, text, scroller) = ((ActivityGrid)window.FindName("Calendar"), (TextBlock)window.FindName("DayText"), (ScrollViewer)window.FindName("Scroller"));
            await Choose(window, "ActivityTab");
            Assert.True(calendar.IsVisible);
            var places = ActivityGrid.Places.In(calendar.ActualWidth, model.Year!.Count);
            Assert.All(Enumerable.Range(0, model.Year.Count).Select(places.Of), r => Assert.True(r.Right <= calendar.ActualWidth + 0.5 && r.Bottom <= calendar.ActualHeight + 0.5));
            var card = Inside<Border>(window).Last(b => b.IsAncestorOf(calendar));
            Assert.InRange(calendar.TransformToAncestor(card).TransformBounds(new(calendar.RenderSize)).Right, 0, card.ActualWidth);

            // One stop for Tab, whose name is the summary.
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(calendar);
            Assert.Equal((model.YearText, true), (peer.GetName(), peer.IsKeyboardFocusable()));
            Assert.Empty(Inside<UIElement>(calendar));
            ((UIElement)window.FindName("AccountChoice")).Focus();
            for (var i = 0; i < 200 && FocusManager.GetFocusedElement(window) != calendar; i++) ((UIElement)FocusManager.GetFocusedElement(window)).MoveFocus(new(FocusNavigationDirection.Next));
            Assert.Same(calendar, FocusManager.GetFocusedElement(window));

            var last = model.Year.Count - 1;
            void Is(int day) => Assert.Equal((model.Year[day], model.Year[day].ToString()), (calendar.Chosen, text.Text));
            async Task Press(Key key, int day)
            {
                var pressed = Pressed(calendar, key, Keyboard.KeyDownEvent);
                calendar.RaiseEvent(pressed);
                await Settle();
                Assert.True(pressed.Handled);
                Is(day);
                var square = calendar.TransformToAncestor(scroller).TransformBounds(places.Of(day));
                Assert.True(square.Top >= -0.5 && square.Bottom <= scroller.ViewportHeight + 0.5, $"{key}: {square} in {scroller.ViewportHeight}");
            }
            Is(last);
            await Press(Key.Down, last);
            await Press(Key.Up, last - 1);
            await Press(Key.Left, last - 8);
            await Press(Key.Right, last - 1);
            await Press(Key.Home, 0);
            await Press(Key.Left, 0);
            await Press(Key.Right, 7);

            // The same day stays chosen after a count, and the mouse chooses too, also from a gap.
            var date = calendar.Chosen!.Date;
            await model.CountAsync();
            await Settle();
            Assert.Equal((date, calendar), (calendar.Chosen.Date, FocusManager.GetFocusedElement(window)));
            var place = places.Of(10);
            calendar.Point(new(place.Right + 0.5, place.Top + 3));
            Is(10);

            // Today moves on at midnight, unless another day was chosen.
            await Press(Key.End, last);
            time = time.AddDays(1);
            await model.LookAgainAsync();
            await Settle();
            Is(model.Year.Count - 1);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(304, 1)]
    [InlineData(460, 1)]
    [InlineData(580, 2)]
    [InlineData(920, 2)]
    public void Models_and_projects_are_ticked_with_the_keyboard_and_fit(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new ManyProjects();
            var all = backend.Accounts().ToList();
            var model = new TokensModel(backend, () => all, () => DateTimeOffset.Now, default);
            var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MinWidth = 0, Width = width, Height = 360 * scale };
#pragma warning disable WPF0001 // The boxes of the app's own look are larger.
            window.ThemeMode = ThemeMode.Light;
#pragma warning restore WPF0001
            window.Show();
            async Task Settle()
            {
                while (!model.CanCount) await Task.Delay(20);
                await model.Showing;
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            await Settle();
            var (button, panel, everything) = ((ToggleButton)window.FindName("FilterButton"), (FrameworkElement)window.FindName("FilterPanel"), (Button)window.FindName("EverythingButton"));
            var (models, projects, scroller) = ((ItemsControl)window.FindName("ModelList"), (ItemsControl)window.FindName("ProjectList"), (ScrollViewer)window.FindName("Scroller"));
            IInputElement Focused() => FocusManager.GetFocusedElement(window);
            string Name(UIElement e) => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(e).GetName();
            async Task Move(FocusNavigationDirection to) { ((UIElement)Focused()).MoveFocus(new(to)); await Settle(); }
            // Both halves of a key, as a check box waits for the second.
            async Task Press(Key key)
            {
                var on = (UIElement)Focused();
                foreach (var half in new[] { Keyboard.KeyDownEvent, Keyboard.KeyUpEvent }) on.RaiseEvent(Pressed(on, key, half));
                await Settle();
            }
            Assert.Equal((false, "Filter"), (panel.IsVisible, Name(button)));
            button.Focus();
            await Press(Key.Space);
            Assert.True(panel.IsVisible);

            // Tab stops once in each list, however long it is.
            await Move(FocusNavigationDirection.Next);
            var boxes = Inside<CheckBox>(models).ToList();
            Assert.Same(boxes[0], Focused());
            await Move(FocusNavigationDirection.Next);
            boxes = Inside<CheckBox>(projects).ToList();
            Assert.Equal((43, boxes[0]), (boxes.Count, Focused()));
            for (var i = 1; i < boxes.Count; i++)
            {
                // The list around it may answer the key first.
                var down = Pressed(boxes[i], Key.Down, Keyboard.KeyDownEvent);
                ((UIElement)Focused()).RaiseEvent(down);
                if (!down.Handled) await Move(FocusNavigationDirection.Down);
                await Settle();
                Assert.Same(boxes[i], Focused());
                var place = boxes[i].TransformToAncestor(scroller).TransformBounds(new(boxes[i].RenderSize));
                Assert.True(place.Top >= -0.5 && (place.Bottom <= scroller.ViewportHeight + 0.5 || place.Height > scroller.ViewportHeight), $"{i}: {place} in {scroller.ViewportHeight}");
            }
            await Move(FocusNavigationDirection.Down);
            Assert.Contains(Focused(), boxes);
            Assert.Equal(("web_shop", @"C:\Users\you\Projects\web_shop"), (Name(boxes[^1]), boxes[^1].ToolTip));

            // Ticking leaves the keyboard where it is, and so does a count.
            boxes[^1].Focus();
            await Press(Key.Space);
            while (model.Total != "1 K") await Task.Delay(20);
            await model.CountAsync();
            await Settle();
            Assert.Equal((boxes[^1], true, "Filter: 1 project"), (Focused(), boxes[^1].IsChecked, Name(button)));

            var root = (FrameworkElement)window.FindName("Root");
            Rect Box(FrameworkElement e) => e.TransformToAncestor(root).TransformBounds(new(0, 0, e.ActualWidth, e.ActualHeight));
            Inside<CheckBox>(models).First().IsChecked = true;
            await Settle();
            foreach (var one in Inside<FrameworkElement>(panel).Where(e => e is TextBlock or ButtonBase).Append(button)) Assert.InRange(Box(one).Right, 0, root.ActualWidth);
            foreach (var text in Inside<TextBlock>(window).Where(t => t.IsVisible && t.Text.Length > 0 && t.TextWrapping == TextWrapping.NoWrap))
            {
                // The _ of an access key isn't drawn.
                var needs = new TextBlock { Text = text.Text.Replace("_", ""), FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
                needs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(text.ActualWidth + 1 >= needs.DesiredSize.Width, $"“{text.Text}” is cut off");
            }
            Assert.InRange(root.ActualHeight - scroller.ActualHeight, 0, root.ActualHeight / 2);

            // At the end of a list the wheel moves the window.
            scroller.ScrollToTop();
            await Settle();
            var list = Inside<ScrollViewer>(panel).Last();
            list.ScrollToBottom();
            await Settle();
            Inside<CheckBox>(list).Last().RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
            await Settle();
            Assert.True(scroller.VerticalOffset > 0);

            everything.Focus();
            everything.RaiseEvent(new(ButtonBase.ClickEvent));
            await Settle();
            Assert.Equal((button, false, false), (Focused(), everything.IsEnabled, boxes[^1].IsChecked));

            // The box under the keyboard goes with its account.
            boxes[^1].Focus();
            all.RemoveAll(a => a.Name == "work");
            await model.CountAsync();
            await Settle();
            Assert.Equal((button, 42), (Focused(), Inside<CheckBox>(projects).Count()));
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(304, 1)]
    [InlineData(450, 1)]
    [InlineData(1000, 2.25)]
    [InlineData(304, 1, "IDR")]
    [InlineData(720, 1)]
    [InlineData(580, 2)]
    [InlineData(580, 2, "IDR")]
    [InlineData(1440, 2)]
    public void Tokens_since_each_reset_fit_and_show_without_use_in_the_period(double width, double scale, string currency = "USD") => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new DemoBackend();
            backend.ChangeTokenChoices(_ => new() { Currency = currency, Rate = 16_000 });
            var main = new MainModel(backend);
            await main.LoadAsync();
            await main.RefreshAsync();
            var model = main.Tokens();
            model.Period = Period.Own;
            model.OwnFrom = model.OwnTo = DateTime.Today.AddYears(-2);
            var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MinWidth = 0, Width = width, Height = 360 * scale };
            window.Show();
            while (!model.CanCount) await Task.Delay(20);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Choose(window, "LimitsTab");
            var (card, root) = ((Border)window.FindName("ResetCard"), (FrameworkElement)window.FindName("Root"));
            Assert.True(model.IsEmpty && card.IsVisible);
            Assert.Contains(Inside<TextBlock>(card), t => t.Text.Contains("whoever was signed in") && t.Text.Contains("which is not a bill"));
            Assert.Equal("Where even use would be by now. A bar ending before it means faster use.", Assert.Single(Inside<TextBlock>((ContentControl)window.FindName("LimitsKey"))).Text);
            Assert.Contains(model.SinceReset, l => l.Price == (currency == "USD" ? "$0.00" : "0.00 IDR"));
            // Each limit has its own bar, which is not about the tokens.
            var bars = Inside<ProgressBar>(card).Where(b => b.IsVisible).ToList();
            Assert.Equal(model.SinceReset.Select(l => (l.Read!.Bar, $"{l.Name} limit, {l.LimitText}, {l.Read.EvenUse.Replace("Even", "even")}")), bars.Select(b => (b.Value, System.Windows.Automation.AutomationProperties.GetName(b))));
            Assert.All(bars, b => Assert.InRange(b.TransformToAncestor(root).TransformBounds(new(b.RenderSize)).Right, 100, root.ActualWidth));
            var texts = Inside<TextBlock>(card).Where(t => t.IsVisible && t.Text.Length > 0).ToList();
            // The limits stand below the name of their account. A screen reader hears both on the line itself.
            Assert.Equal(model.SinceReset.Select(l => l.Owner).Distinct(), model.LimitGroups.Select(g => g.Name));
            Assert.All(model.LimitGroups, g => Assert.Contains(texts, t => t.Text == g.Name));
            Assert.Equal(model.SinceReset.Select(l => l.Name), texts.Where(t => t.DataContext is TokenLine line && t.Text == line.Limit).Select(System.Windows.Automation.AutomationProperties.GetName));
            // Beside a limit, the number has to say what it is.
            Assert.All(model.SinceReset, l => Assert.Contains(texts, t => t.Text == l.LimitText));
            var spoken = texts.Select(t => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(t).GetName()).ToList();
            Assert.All(model.SinceReset, l => Assert.Contains($"{l.Tokens} tokens", spoken));
            foreach (var text in texts)
            {
                Assert.InRange(text.TransformToAncestor(root).TransformBounds(new(0, 0, text.ActualWidth, 1)).Right, 0, root.ActualWidth);
                if (text.TextWrapping != TextWrapping.NoWrap) continue;
                var needs = new TextBlock { Text = text.Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily };
                needs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(text.ActualWidth + 1 >= needs.DesiredSize.Width, $"“{text.Text}” is cut off");
            }
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(450, 1)]
    [InlineData(1000, 2.25)]
    [InlineData(304, 1)]
    [InlineData(720, 1)]
    [InlineData(580, 2)]
    [InlineData(1440, 2)]
    public void The_comparison_with_the_plans_fits_and_opens_the_list(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var main = new MainModel(new DemoBackend());
            await main.LoadAsync();
            var model = main.Tokens();
            var opened = 0;
            var window = new PageWindow(new TokensPage(model) { OpenSubscriptions = () => opened++ }) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MinWidth = 0, Width = width, Height = 360 * scale };
            window.Show();
            while (!model.CanCount) await Task.Delay(20);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Choose(window, "PlansTab");
            var (card, button) = ((Border)window.FindName("PlanCard"), (Button)window.FindName("PlansButton"));
            Assert.Equal(3, model.Plans.Count);
            Assert.All(model.Plans, p => Assert.EndsWith("% of the plan price", p.Result));
            // One bar for each, all as wide and at the same place, or their marks wouldn't stand below each other.
            var bars = Inside<PlanBar>(card).Where(b => b.IsVisible).ToList();
            Assert.Equal(model.Plans.Select(p => p.Spoken), bars.Select(b => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(b).GetName()));
            Assert.Equal(model.Plans.Select(p => (object)p.Spoken), bars.Select(b => b.ToolTip));
            var place = Assert.Single(bars.Select(b => b.TransformToAncestor(card).TransformBounds(new(b.RenderSize))).Select(r => (Math.Round(r.Left, 1), Math.Round(r.Right, 1))).Distinct());
            Assert.InRange(place.Item2 - place.Item1, 100, card.ActualWidth);
            Assert.Contains("ChatGPT: work", model.PlansNote);
            var texts = Inside<TextBlock>(card).Where(t => t.IsVisible && t.Text.Length > 0).ToList();
            Assert.All(model.Plans.SelectMany(p => new[] { p.Name, p.Result, p.Detail }).Append(model.PlansNote).Append(model.PlansScale), t => Assert.Contains(texts, shown => shown.Text == t));
            foreach (var part in texts.Append<FrameworkElement>(button))
                Assert.InRange(part.TransformToAncestor(card).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, card.ActualWidth);
            Assert.All(texts.Where(t => !button.IsAncestorOf(t) && !((UIElement)window.FindName("Filters")).IsAncestorOf(t)), t => Assert.Equal(TextWrapping.Wrap, t.TextWrapping));
            button.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal(1, opened);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(304, 1)]
    [InlineData(720, 1)]
    [InlineData(580, 2)]
    [InlineData(1440, 2)]
    public void A_budget_is_saved_with_Enter_and_answers_beside_its_button(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new DemoBackend();
            backend.ChangeTokenChoices(c => c with { Budget = null });
            var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
            var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MinWidth = 0, Width = width, Height = 360 * scale };
            window.Show();
            async Task Settled()
            {
                while (!model.CanCount) await Task.Delay(20);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            await Settled();
            await Choose(window, "PlansTab");
            T Named<T>(string name) => (T)window.FindName(name);
            var (card, box, answer, month) = (Named<Border>("BudgetCard"), Named<TextBox>("BudgetBox"), Named<TextBlock>("BudgetAnswer"), Named<TextBlock>("MonthText"));
            var (bar, bell) = (Named<ProgressBar>("MonthBar"), Named<CheckBox>("BudgetBell"));
            Assert.Equal((false, false, false, true), (answer.IsVisible, month.IsVisible, bar.IsVisible, bell.IsChecked));
            void Enter() => box.RaiseEvent(Pressed(window, Key.Enter, Keyboard.KeyDownEvent));
            async Task Fits()
            {
                await Settled();
                foreach (var part in Inside<TextBlock>(card).Where(t => t.IsVisible && t.Text.Length > 0).Concat<FrameworkElement>([box, bell, Named<Button>("BudgetButton")]))
                    Assert.InRange(part.TransformToAncestor(card).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, card.ActualWidth);
                // In sight, as the person's eyes are on the button.
                var scroller = Named<ScrollViewer>("Scroller");
                Assert.InRange(answer.TransformToAncestor(scroller).Transform(new(0, answer.ActualHeight)).Y, 0, scroller.ViewportHeight + 1);
            }
            box.Text = "a lot";
            Enter();
            await Fits();
            Assert.StartsWith("“a lot” isn’t an amount.", answer.Text);
            box.Text = "0.01";
            Enter();
            while (model.Month is null) await Task.Delay(20);
            await Fits();
            Assert.Equal(("Saved.", 100, true), (answer.Text, bar.Value, bar.IsVisible));
            Assert.EndsWith(" of $0.01. The budget is reached.", month.Text);
            Assert.Equal(month.Text, AutomationProperties.GetName(bar));
            Assert.Equal("Budget for a month, in USD", AutomationProperties.GetName(box));
            bell.IsChecked = false;
            Assert.False(backend.LoadTokenChoices().TellBudget);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_top_of_the_page_leaves_most_of_the_smallest_window_to_the_figures(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new HeldUp();
            backend.Gate.Reset();
            var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
            var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            window.Show();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var (bar, root, scroller) = ((FrameworkElement)window.FindName("Header"), (FrameworkElement)window.FindName("Root"), (FrameworkElement)window.FindName("Scroller"));
            void Fits()
            {
                Assert.InRange(root.ActualHeight - scroller.ActualHeight, 0, root.ActualHeight / 3);
                var buttons = Inside<Button>(bar).ToList();
                Assert.Equal(3, buttons.Count);
                Assert.All(buttons, b => Assert.InRange(b.TransformToAncestor(root).TransformBounds(new(0, 0, b.ActualWidth, b.ActualHeight)).Right, 0, root.ActualWidth));
            }
            Fits();

            // The rest is in a menu, as large as the window's text.
            var more = (Button)window.FindName("MoreButton");
            more.RaiseEvent(new(ButtonBase.ClickEvent));
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal((true, scale), (more.ContextMenu.IsOpen, ((ScaleTransform)more.ContextMenu.LayoutTransform).ScaleX));
            Assert.Equal(["_Speed and savings…", "_Make a picture…", "_Prices and currency…", "Other _folders…", "Other _computers…", "On your p_hone…", "Moni_toring systems…", "Start _over…", "_Erase and stop counting…"], more.ContextMenu.Items.Cast<MenuItem>().Select(i => i.Header));
            // Some of it has to wait for the count.
            IEnumerable<bool> On() => more.ContextMenu.Items.Cast<MenuItem>().Select(i => i.IsEnabled);
            Assert.False(model.CanCount);
            Assert.Equal([true, false, true, true, true, true, true, false, false], On());
            backend.Gate.Set();
            while (!model.CanCount) await Task.Delay(20);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.All(On(), Assert.True);
            more.ContextMenu.IsOpen = false;
            // What it says about the last count is longer.
            Assert.StartsWith("Counted ", model.State);
            Fits();
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(1, true, "en-US")]
    [InlineData(2, false, "th-TH")]
    public void A_picture_has_one_size_and_holds_no_names(double scale, bool light, string culture) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var time = new DateTimeOffset(new DateTime(2030, 12, 30, 12, 0, 0));
            var backend = new FakeBackend { Email = "marker-mail@example.com", Whole = time.AddDays(-200), Choices = new() { Currency = "VND", Rate = 26_000 } };
            // Everything that can be on it at once: a full year, every badge, and all notes.
            string[] models = ["claude-opus-5-6", "claude-sonnet-5-6", "claude-haiku-5-5", "gpt-5.4-nano", "marker-model"];
            backend.Tokens["work"] = [.. Enumerable.Range(0, 364).Select(d => new TokenUse(time.AddDays(-d), models[d % 5], @"C:\marker-folder\marker-project", "marker-chat", 1000, 9_000_000, 0, 0, 1000))];
            var work = backend.Accounts().Single(a => a.Name == "work") with { Name = "marker-account" };
            backend.Tokens["marker-account"] = backend.Tokens["work"];
            var model = new TokensModel(backend, () => [work, Account.Default(Provider.Claude)], () => time, default);
            Assert.False(model.CanPicture);
            await model.CountAsync();
            Assert.True(model.CanPicture);
            // What was counted before stays when the records can't be read again, and the picture says that there may be more.
            backend.Counting = a => { if (a.Name == "marker-account") throw new IOException(); };
            await model.CountAsync();
            async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 500); await Task.Delay(10); } }
            model.Account = model.AccountChoices[1].Key;
            await Until(() => model.Lines is [{ Name: "Claude: marker-account" }]);
            model.Projects[0].IsChosen = true;
            foreach (var choice in model.Models) choice.IsChosen = true;
            await model.CloseChatAsync();

            System.Windows.Media.Imaging.BitmapSource? copied = null;
            var busy = false;
            var dialog = new SharePictureDialog(model, p => copied = busy ? throw new System.Runtime.InteropServices.COMException() : p)
                { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
#pragma warning disable WPF0001 // As the app does. It gives the parts their look.
            dialog.ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
            dialog.Show();
            async Task Settle() => await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var (save, copy, status) = ((Button)dialog.FindName("SaveButton"), (Button)dialog.FindName("CopyButton"), (TextBlock)dialog.FindName("StatusText"));
            var (card, words, periods) = ((ShareCard)dialog.FindName("Card"), (TextBox)dialog.FindName("Words"), (ComboBox)dialog.FindName("PeriodBox"));
            Assert.False(save.IsEnabled || copy.IsEnabled);
            await Until(() => save.IsEnabled && copy.IsEnabled);
            Assert.Equal(["On screen: last 30 days", "2030 in review"], periods.Items.Cast<RecapPeriod>().Select(p => p.ToString()));
            Assert.Equal("omnigraft-2030-12-30.png", dialog.FileName);
            Assert.DoesNotContain("VND", words.Text);

            periods.SelectedIndex = 1;
            // The picture of the period before can't be saved under this one's name.
            Assert.False(save.IsEnabled || copy.IsEnabled);
            await Until(() => save.IsEnabled);
            var price = (CheckBox)dialog.FindName("PriceBox");
            price.IsChecked = true;
            price.RaiseEvent(new(ButtonBase.ClickEvent));
            await Settle();
            Assert.Equal("omnigraft-2030.png", dialog.FileName);
            foreach (var part in new[] { "2030 in review", "Active days: 364 (of 364)", "VND+", "Counts only one account and some models and some projects. Some records couldn’t be read, so tokens may be missing.", "Complete since", "claude-opus-5-6", "others",
                         "1 billion tokens, 100 days in a row, 100 active days, 90% reused from cache, 5 or more models" })
                Assert.Contains(part, words.Text);
            Assert.Equal(words.Text, AutomationProperties.GetName(card));
            var texts = Inside<TextBlock>(card).Where(t => t.IsVisible).ToList();
            Assert.Contains(texts, t => t.Text == "2030 in review");
            Assert.Equal(5, texts.Count(t => t.Parent is Border || VisualTreeHelper.GetParent(t) is Border { CornerRadius.TopLeft: 17 }));
            Assert.DoesNotContain("marker", string.Join('\n', texts.Select(t => t.Text).Append(words.Text).Append(dialog.FileName)));
            var boxes = texts.Where(t => t.Text.Length > 0).Select(t => (t.Text, Place: t.TransformToAncestor(card).TransformBounds(new(0, 0, t.ActualWidth, t.ActualHeight)))).ToList();
            foreach (var (text, place) in boxes)
            {
                Assert.True(new Rect(40, 20, 1120, 640).Contains(place), $"{text} is at {place}");
                Assert.DoesNotContain(boxes, b => b.Text != text && Rect.Intersect(b.Place, place) is { IsEmpty: false, Width: > 1, Height: > 1 });
            }

            copy.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal("Copied.", status.Text);
            var pixel = new byte[4];
            copied!.CopyPixels(new(2, 2, 1, 1), pixel, 4, 0);
            Assert.Equal((255, light), (pixel[3], pixel[0] > 128));
            busy = true;
            copy.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.StartsWith("The picture couldn’t be copied", status.Text);
            var path = Path.Combine(folder, "a.png");
            dialog.Save(path);
            Assert.Equal("Saved.", status.Text);
            Assert.Equal([path], Directory.GetFiles(folder));
            using (var file = File.OpenRead(path))
            {
                var read = System.Windows.Media.Imaging.BitmapFrame.Create(file, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                Assert.Equal((1200, 675), (read.PixelWidth, read.PixelHeight));
            }
            // Another picture is not saved yet.
            price.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal("", status.Text);
            dialog.Save(Path.Combine(folder, "gone", "a.png"));
            Assert.StartsWith("The picture couldn’t be saved.", status.Text);
            await Settle();
            var root = (FrameworkElement)dialog.FindName("Root");
            foreach (var part in new FrameworkElement[] { save, copy, status, (CheckBox)dialog.FindName("BadgesBox") })
            {
                var place = part.TransformToAncestor(root).TransformBounds(new(0, 0, part.ActualWidth, part.ActualHeight));
                Assert.True(place.Left >= 0 && place.Right <= root.ActualWidth && place.Bottom <= root.ActualHeight, $"{part} is at {place}");
            }
            dialog.Close();

            // Without use in the period it begins with the year, and the period says that there is nothing.
            time = time.AddDays(1);
            model.Period = Period.Today;
            await Until(() => !model.HasUse);
            var empty = new SharePictureDialog(model, _ => { }) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
#pragma warning disable WPF0001
            empty.ThemeMode = ThemeMode.Light;
#pragma warning restore WPF0001
            empty.Show();
            await Until(() => ((Button)empty.FindName("SaveButton")).IsEnabled);
            Assert.Equal("omnigraft-2030.png", empty.FileName);
            ((ComboBox)empty.FindName("PeriodBox")).SelectedIndex = 0;
            await Until(() => ((TextBlock)empty.FindName("EmptyText")).Text.Length > 0);
            Assert.False(((Button)empty.FindName("SaveButton")).IsEnabled || ((Button)empty.FindName("CopyButton")).IsEnabled);
            empty.Close();
        }
        finally { TextSize.Scale = before; Directory.Delete(folder, recursive: true); }
    }, culture);

    [Theory]
    [InlineData(440, 1, "en-US")]
    [InlineData(1080, 2, "de-DE")]
    [InlineData(640, 2, "en-US")]
    public void Prices_are_typed_kept_and_undone_and_every_box_fits_and_has_a_name(double width, double scale, string culture) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new DemoBackend();
            var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
            await model.CountAsync();
            var dialog = new PricesDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Width = width };
            dialog.Show();
            async Task Settle() => await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Settle();
            var (list, root) = ((ItemsControl)dialog.FindName("List"), (FrameworkElement)dialog.FindName("Root"));
            var line = (PriceLine)list.Items[0]!;
            // The one without a price comes first.
            Assert.Equal(("Model not recorded", "No price", PriceKind.List), (line.Name, line.ListText, line.Kind));
            Assert.Equal(model.PricedModels().Count, list.Items.Count);

            line.Kind = PriceKind.Own;
            await Settle();
            var row = (ContentPresenter)list.ItemContainerGenerator.ContainerFromIndex(0);
            var boxes = Inside<TextBox>(row).Where(b => b.IsVisible && b.TemplatedParent is not ComboBox).ToList();
            Assert.Equal(5, boxes.Count);
            Assert.Equal(5, boxes.Select(System.Windows.Automation.AutomationProperties.GetName).Where(n => n.Contains("Model not recorded")).Distinct().Count());
            Assert.StartsWith("Type a price in every box.", line.Problem);
            async Task Type(int box, string text)
            {
                boxes[box].Focus();
                boxes[box].Text = text;
                boxes[(box + 1) % 5].Focus();
                await Settle();
            }
            for (var i = 0; i < 4; i++) await Type(i, "2");
            Assert.Equal(0, model.Choices.Changes);
            await Type(4, "a lot");
            Assert.StartsWith("“a lot” isn’t a price.", line.Problem);
            Assert.Contains(culture == "de-DE" ? "like 2,50" : "like 2.50", line.Problem);
            foreach (var part in Inside<FrameworkElement>(row).Where(e => e is TextBox or ComboBox or TextBlock && e.IsVisible))
                Assert.InRange(part.TransformToAncestor(root).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 0, root.ActualWidth);

            // Closing says once that this isn't kept, and then keeps the number just typed.
            dialog.Close();
            Assert.True(dialog.IsVisible);
            Assert.StartsWith("Model not recorded isn’t saved.", ((TextBlock)dialog.FindName("UnsavedText")).Text);
            boxes[4].Focus();
            boxes[4].Text = culture == "de-DE" ? "0,5" : "0.5";
            dialog.Close();
            Assert.False(dialog.IsVisible);
            Assert.Equal(new OwnPrice(2, 2, 2, 0.5, 2), backend.LoadTokenChoices().Prices[""]);

            // Another line that follows a model changes with it, and the list price undoes a line.
            PriceLine Line(string name, Action? saved = null) => new(name, model, saved ?? (() => { }));
            var follower = Line("");
            Assert.True(follower.IsOwn && follower.Boxes[4].Price == 0.5);
            follower.Kind = PriceKind.Same;
            Assert.StartsWith("Choose the model.", follower.Problem);
            Assert.True(model.Choices.Prices.ContainsKey(""));
            follower.Same = "gpt-6-sol";
            Assert.Equal(("", "gpt-6-sol", false), (follower.Problem, model.Choices.SameAs[""], model.Choices.Prices.ContainsKey("")));
            var sol = Line("gpt-6-sol", follower.Look);
            sol.Kind = PriceKind.Own;
            sol.Boxes[0].Text = "77";
            Assert.Contains("Input $77", follower.Detail);
            sol.Kind = PriceKind.List;
            Assert.DoesNotContain("77", follower.Detail + sol.Detail);
            follower.Kind = PriceKind.List;
            Assert.Equal((0, "This model’s tokens are left out of the cost."), (model.Choices.Changes, follower.Detail));
        }
        finally { TextSize.Scale = before; }
    }, culture);

    [Fact]
    public void Prices_survive_a_failed_read_a_change_by_hand_and_the_mouse_wheel() => OnWindowThread(async () =>
    {
        OwnPrice One(double price) => new(price, price, price, price, price);
        var backend = new FakeBackend { Choices = new() { Prices = Enumerable.Range(1, 9).ToDictionary(i => $"model-{i}", i => One(i)), Currency = "SAR", Rate = 3.75, RateSet = new(2030, 5, 14) } };
        var model = new TokensModel(backend, () => [Account.Default(Provider.Claude)], () => DateTimeOffset.Now, default);
        await model.CountAsync();
        var dialog = new PricesDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MaxHeight = 400 };
        dialog.Show();
        async Task Settle() => await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Settle();
        var list = (ItemsControl)dialog.FindName("List");
        PriceLine Line(int i) => (PriceLine)list.Items[i - 1]!;

        // The file is in use while the tokens are counted, and then changed by hand.
        backend.ChoicesProblem = new GraftException("It can't be read.");
        await model.CountAsync();
        Assert.Empty(model.Choices.Prices);
        backend.ChoicesProblem = null;
        backend.Choices = backend.Choices with { Prices = backend.Choices.Prices.Append(new("by-hand", One(50))).ToDictionary() };
        Line(2).Boxes[0].Text = "70";
        Assert.Equal((10, 50, 70, 3), (backend.Choices.Prices.Count, backend.Choices.Prices["by-hand"].Input, backend.Choices.Prices["model-2"].Input, backend.Choices.Prices["model-3"].Input));
        // The price that is saved can be taken back, though the last read didn't find it.
        backend.ChoicesProblem = new GraftException("It can't be read.");
        await model.CountAsync();
        backend.ChoicesProblem = null;
        Line(3).Kind = PriceKind.List;
        Assert.Equal((false, "SAR", 3.75), (backend.Choices.Prices.ContainsKey("model-3"), backend.Choices.Currency, backend.Choices.Rate));
        // So can the currency.
        backend.ChoicesProblem = new GraftException("It can't be read.");
        await model.CountAsync();
        backend.ChoicesProblem = null;
        var currency = (CurrencyLine)((FrameworkElement)dialog.FindName("CurrencyPanel")).DataContext;
        Assert.Contains("You typed this rate", currency.Note);
        currency.Code = "USD";
        Assert.Equal(("USD", 9), (backend.Choices.Currency, backend.Choices.Prices.Count));

        // A box that isn't open leaves the wheel to the list of models.
        SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(dialog).Handle);
        var scroller = (ScrollViewer)dialog.FindName("Scroller");
        Line(5).Kind = PriceKind.Same;
        Line(5).Same = "gpt-6-sol";
        var saved = backend.Choices;
        async Task Wheel(int line, string name)
        {
            scroller.ScrollToTop();
            await Settle();
            var box = Inside<ComboBox>(list.ItemContainerGenerator.ContainerFromIndex(line - 1)).Single(b => b.Name == name);
            Assert.True(box.Focus() && box.IsKeyboardFocusWithin);
            await Settle();
            var before = scroller.VerticalOffset;
            foreach (var delta in new[] { -120, 120, 120 })
            {
                var turn = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
                box.RaiseEvent(turn);
                if (!turn.Handled) box.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = Mouse.MouseWheelEvent });
                await Settle();
                if (delta < 0) Assert.True(scroller.VerticalOffset > before);
            }
            Assert.Same(saved, backend.Choices);
        }
        await Wheel(4, "KindBox");
        await Wheel(5, "KindBox");
        await Wheel(5, "SameBox");

        // Typed prices come back after a look at the other choices.
        var listed = new PriceLine("claude-opus-5-6", model, () => { }) { Kind = PriceKind.Own };
        listed.Boxes[1].Text = "44";
        listed.Kind = PriceKind.List;
        Assert.DoesNotContain("claude-opus-5-6", backend.Choices.Prices.Keys);
        listed.Kind = PriceKind.Own;
        Assert.Equal(44, backend.Choices.Prices["claude-opus-5-6"].Output);

        // Closing saves nothing over a currency that was changed by hand.
        backend.Choices = backend.Choices with { Currency = "EUR", Rate = 0.9 };
        dialog.Close();
        Assert.Equal((false, "EUR"), (dialog.IsVisible, backend.Choices.Currency));
    });

    [Theory]
    [InlineData(440, 1, "en-US")]
    [InlineData(640, 2, "de-DE")]
    public void A_currency_is_shown_only_with_a_rate_of_its_own(double width, double scale, string culture) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new DemoBackend();
            var model = new TokensModel(backend, backend.Accounts, () => new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero), default);
            await model.CountAsync();
            var dialog = new PricesDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Width = width };
            dialog.Show();
            async Task Settle() => await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var (root, code, rate, line) = ((FrameworkElement)dialog.FindName("Root"), (TextBox)dialog.FindName("CodeBox"), (TextBox)dialog.FindName("RateBox"),
                (CurrencyLine)((FrameworkElement)dialog.FindName("CurrencyPanel")).DataContext);
            async Task Type(TextBox box, string text)
            {
                box.Focus();
                box.Text = text;
                await Settle();
            }
            async Task Leave() { ((FrameworkElement)dialog.FindName("CodeBox")).MoveFocus(new(FocusNavigationDirection.Next)); await Settle(); }
            string Shown() => $"{model.Choices.Currency} {model.Choices.Rate:0.##}";
            await Settle();
            Assert.Equal(("USD", false), (code.Text, rate.IsVisible));

            await Type(code, "SA");
            Assert.Equal("", line.Problem);
            await Type(code, "SAR");
            Assert.StartsWith("Type what 1 US dollar is in SAR.", line.Problem);
            // The next stop for Tab, which wasn't there when the first letter was typed.
            await Leave();
            Assert.Same(rate, FocusManager.GetFocusedElement(dialog));
            Assert.Equal("1 US dollar in SAR", AutomationProperties.GetName(rate));
            Assert.InRange(rate.TransformToAncestor(root).TransformBounds(new(0, 0, rate.ActualWidth, 1)).Right, 0, root.ActualWidth);
            var example = 3.75.ToString("0.00");
            await Type(rate, "0");
            code.Focus();
            Assert.StartsWith("“0” isn’t a rate.", line.Problem);
            Assert.Contains($"like {example}", line.Problem);
            Assert.Equal("USD 1", Shown());
            await Type(rate, example);
            code.Focus();
            await Settle();
            Assert.Equal(("", "SAR", 3.75, new DateOnly(2030, 5, 14)), (line.Problem, model.Choices.Currency, model.Choices.Rate, model.Choices.RateSet));
            Assert.Contains("You typed this rate on ", line.Note);

            // The rate of one currency is never used for another.
            await Type(code, "EUR");
            Assert.Equal(("", $"SAR {example}"), (rate.Text, Shown()));
            dialog.Close();
            Assert.True(dialog.IsVisible);
            Assert.StartsWith("The currency isn’t saved.", ((TextBlock)dialog.FindName("UnsavedText")).Text);
            await Type(code, "SAR");
            Assert.Equal((example, ""), (rate.Text, line.Problem));
            await Type(code, "USD");
            Assert.Equal(("USD 1", (DateOnly?)null), (Shown(), model.Choices.RateSet));
            await Type(code, "US");
            dialog.Close();
            Assert.StartsWith("Type the three letters", line.Problem);
            dialog.Close();
            Assert.False(dialog.IsVisible);
        }
        finally { TextSize.Scale = before; }
    }, culture);

    private sealed class ManyProjects : DemoBackend, IBackend
    {
        TokenCount IBackend.SavedTokens(Account account) => Count(account);
        TokenCount IBackend.CountTokens(Account account, IProgress<double> progress, CancellationToken cancel) => Count(account);
        private static TokenUse Use(string project) => new(DateTimeOffset.Now, "a-model-with-a-rather-long-name", $@"C:\Users\you\Projects\{project}", "a", 0, 0, 0, 0, 1000);
        private static TokenCount Count(Account account) => new(account switch
        {
            { Provider: Provider.Claude, IsDefault: true } => [.. Enumerable.Range(10, 40).Select(i => Use($"project-{i}")), .. new[] { "first", "second" }.Select(f => Use($@"a-long-name-without-any-spaces-for-the-{f}-folder\app"))],
            { Provider: Provider.Claude, Name: "work" } => [Use("web_shop")],
            _ => [],
        }, DateTimeOffset.MinValue);
    }

    [Theory]
    [InlineData("en-GB")]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void Own_dates_are_shown_and_suggested_as_the_boxes_read_them(string culture) => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default) { Period = Period.Own };
        var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        async Task Settle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        while (!model.CanCount) await Task.Delay(20);
        await Settle();
        var today = DateTime.Today;
        var last = (DatePicker)window.FindName("LastDay");
        var box = Inside<DatePickerTextBox>(last).Single();
        var shown = box.Text;
        // Elsewhere these cultures count the years in another way.
        Assert.Equal(culture == "en-GB", shown == today.ToString("d"));
        async Task Type(string text)
        {
            box.Text = text;
            box.RaiseEvent(Pressed(box, Key.Enter, Keyboard.KeyDownEvent));
            await Settle();
        }
        void IsToday(string problem) => Assert.Equal((shown, today, today, problem), (box.Text, last.SelectedDate, model.OwnTo, model.DateProblem));

        await Type("");
        IsToday("");
        await Type("soon");
        Assert.StartsWith("“soon” isn’t a date. Type one like ", model.DateProblem);
        IsToday(model.DateProblem);
        // The day it already has is a good answer too, and so is what the message suggests.
        await Type(today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        IsToday("");
        await Type("soon");
        var suggested = model.DateProblem.Split("like ")[1].TrimEnd('.');
        await Type(today.AddDays(-3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((today.AddDays(-3), ""), (model.OwnTo, model.DateProblem));
        await Type(suggested);
        IsToday("");
        // Correcting it takes the message away, before Enter.
        await Type("soon");
        box.Text = shown[..^1];
        Assert.Equal("", model.DateProblem);
        box.Text = shown;

        // The chart names the same months and days.
        while (model.Bars.Count != 30) await Task.Delay(20);
        var day = new DateTime(2030, 5, 7);
        Assert.Contains("7", TokensModel.Columns(day, day, hours: false).Single().Name);
        Assert.Contains("2030", TokensModel.Columns(new(2030, 1, 1), day, hours: false)[^1].Name);
        window.Close();
    }, culture);
}
