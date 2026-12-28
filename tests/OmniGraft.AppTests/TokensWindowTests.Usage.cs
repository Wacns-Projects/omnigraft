using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The tabs of Usage and cost, its chart, and what it shows when there is little or nothing.</summary>
public sealed partial class TokensWindowTests
{
    private static async Task Choose(Window window, string tab)
    {
        ((TabControl)window.FindName("Tabs")).SelectedItem = window.FindName(tab);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static async Task<PageWindow> Usage(TokensModel model, double width = 900, double height = 700)
    {
        var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, MinWidth = 0, Width = width, Height = height };
        window.Show();
        await Counted(window, model);
        return window;
    }

    private static async Task Counted(Window window, TokensModel model)
    {
        do await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); while (!model.CanCount);
        await model.Showing;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    [Fact]
    public void Each_tab_shows_only_the_choices_that_count_there_and_they_keep_what_was_chosen() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = await Usage(model);
        string[] Shown() => new[] { "PeriodChoice", "AccountChoice", "MeasureChoice", "FilterButton" }.Where(n => ((UIElement)window.FindName(n)).IsVisible).ToArray();
        var (tabs, account) = ((TabControl)window.FindName("Tabs"), (ComboBox)window.FindName("AccountChoice"));
        Assert.Equal(["PeriodChoice", "AccountChoice", "MeasureChoice", "FilterButton"], Shown());
        // The keyboard begins at the tabs, and the arrow keys go from one to the next.
        Assert.Same(window.FindName("OverviewTab"), FocusManager.GetFocusedElement(window));
        Assert.Equal((AutomationControlType.Tab, 4), (UIElementAutomationPeer.CreatePeerForElement(tabs).GetAutomationControlType(), tabs.Items.Count));

        (model.Period, model.ByPrice, account.SelectedIndex) = (Period.Week, false, 1);
        var chosen = model.Account;
        Assert.NotEqual("", chosen);
        foreach (var (tab, shown) in new (string, string[])[] { ("PlansTab", ["AccountChoice"]), ("LimitsTab", ["AccountChoice", "FilterButton"]), ("ActivityTab", ["AccountChoice", "MeasureChoice", "FilterButton"]),
            ("OverviewTab", ["PeriodChoice", "AccountChoice", "MeasureChoice", "FilterButton"]) })
        {
            ((UIElement)FocusManager.GetFocusedElement(window)).MoveFocus(new(tab == "OverviewTab" ? FocusNavigationDirection.First : FocusNavigationDirection.Right));
            await Choose(window, tab);
            await Counted(window, model);
            Assert.Equal(shown, Shown());
            Assert.Equal((chosen, chosen, Period.Week, false), (model.Account, account.SelectedValue, model.Period, model.ByPrice));
        }
        // The budget is for every account, so the choice of one stands inside the other card.
        await Choose(window, "PlansTab");
        Assert.True(((Border)window.FindName("PlanCard")).IsAncestorOf(account));
        // One without a plan leaves the card, or there would be no way back.
        model.Account = model.AccountChoices.First(a => a.Value == "Claude: studio").Key;
        await Counted(window, model);
        Assert.Equal((false, true, true), (model.HasPlans, model.HasNoPlans, account.IsVisible));
        window.Close();
    });

    [Fact]
    public void Columns_are_split_by_app_and_plain_with_one() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default) { Split = SplitBy.Project };
        var window = await Usage(model);
        Assert.Equal(["Claude", "ChatGPT"], model.Apps.Select(a => a.Name));
        Assert.True(((ItemsControl)window.FindName("Legend")).HasItems);
        var both = model.Bars.First(b => b.Parts.Count == 2);
        Assert.Equal([Provider.Claude, Provider.ChatGpt], both.Parts.Select(p => p.App));
        Assert.Equal(1, both.Parts.Sum(p => p.Share), 9);
        Assert.Matches(@"^.+: \$.+ \(Claude \$.+, ChatGPT \$.+\)$", both.Spoken);
        Assert.DoesNotContain("(", model.Highest);
        // Each column says its value to a screen reader and under the mouse.
        var columns = Inside<TokenColumn>(window).ToList();
        Assert.Equal(model.Bars.Select(b => b.Spoken), columns.Select(c => UIElementAutomationPeer.CreatePeerForElement(c).GetName()));
        Assert.Equal(model.Bars.Select(b => (object)b.Spoken), columns.Select(c => c.ToolTip));
        // A project of both apps has the colour of neither, and names them.
        Assert.All(model.Lines, l => Assert.Equal(l.Apps == "Claude and ChatGPT", l.Provider is null));
        Assert.Contains(model.Lines, l => l.Provider is null);
        model.Split = SplitBy.Account;
        await Counted(window, model);
        Assert.All(model.Lines, l => Assert.StartsWith(Providers.Label(l.Provider!.Value) + ": ", l.Name));

        model.Account = model.AccountChoices.First(a => a.Value == "ChatGPT: work").Key;
        await Counted(window, model);
        Assert.Empty(model.Apps);
        Assert.All(model.Bars, b => Assert.Empty(b.Parts));
        Assert.All(model.Lines, l => Assert.Null(l.Provider));
        window.Close();
    });

    [Fact]
    public void The_parts_of_a_column_have_a_gap_between_them_and_never_vanish()
    {
        var two = TokenColumn.Places(new(40, 100), 0.5, [0.6, 0.4]);
        Assert.Equal([new Rect(6, 70, 28, 30), new Rect(6, 50, 28, 18)], two.Select(r => new Rect(r.X, Math.Round(r.Y, 6), r.Width, Math.Round(r.Height, 6))));
        // Very little is still seen, and nothing isn't.
        Assert.Equal(2, TokenColumn.Places(new(40, 100), 0.0001, [1]).Single().Height);
        Assert.Equal(1, TokenColumn.Places(new(40, 100), 1, [0.999, 0.001])[1].Height);
        Assert.Empty(TokenColumn.Places(new(40, 100), 0, [1]));
        Assert.Equal(1, TokenColumn.Places(new(2, 100), 1, [1]).Single().Width);
    }

    [Fact]
    public void Splitting_by_app_adds_up_to_the_same_as_before()
    {
        var day = new DateTime(2030, 5, 7);
        var columns = TokensModel.Columns(day, day.AddDays(2), hours: false);
        TokenUse Use(string model, long output) => new(DateTimeOffset.Now, model, "p", "s", 5, 0, 0, 0, output);
        var uses = new[] { (Use("claude-opus-5-6", 1000), day.AddHours(3), Provider.Claude), (Use("unknown", 70), day.AddHours(4), Provider.ChatGpt), (Use("claude-opus-5-6", 10), day.AddDays(2), Provider.Antigravity), (Use("grok-4.6", 20), day.AddDays(2), Provider.Grok),
            (Use("claude-opus-5-6", 999), day.AddTicks(-1), Provider.Claude) };
        var prices = new PriceTable(new());
        var byApp = TokensModel.FillByApp(columns, uses, prices);
        Assert.Equal([1, 1, 0, 0, 0], byApp[0].Select(s => s.Replies));
        Assert.Equal([0, 0, 1, 0, 1], byApp[2].Select(s => s.Replies));
        Assert.Equal(TokensModel.Fill(columns, uses.Select(u => (u.Item1, u.Item2)), prices), byApp.Select(c => c.Aggregate((a, b) => a + b)));
    }

    [Theory]
    [InlineData(304)]
    [InlineData(900)]
    public void Without_use_or_limits_each_tab_says_so_and_what_to_do(double width) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = await Usage(model, width);
        var root = (FrameworkElement)window.FindName("Root");
        foreach (var (tab, text) in new[] { ("OverviewTab", "No tokens were used in this period."), ("PlansTab", "Nothing to compare yet."), ("LimitsTab", "No running limit is known here."), ("ActivityTab", "No tokens were used in the last year.") })
        {
            await Choose(window, tab);
            var shown = Assert.Single(Inside<TextBlock>(window), t => t.IsVisible && t.Text.StartsWith(text));
            Assert.InRange(shown.TransformToAncestor(root).TransformBounds(new(shown.RenderSize)).Right, 1, root.ActualWidth);
            Assert.True(((UIElement)window.FindName("AccountChoice")).IsVisible);
        }
        // There is no budget, and no empty place for one.
        Assert.Equal(width < 330 ? 1 : 3, window.PageAs<TokensPage>().FigureColumns);
        window.Close();
    });

    [Fact]
    public void What_cannot_be_read_is_not_told_as_no_use() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { TokenProblem = new IOException("In use.") };
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = await Usage(model);
        Assert.True(((UIElement)window.FindName("ProblemText")).IsVisible);
        foreach (var tab in new[] { "OverviewTab", "ActivityTab" })
        {
            await Choose(window, tab);
            Assert.Single(Inside<TextBlock>(window), t => t.IsVisible && t.Text == model.UnreadText);
            Assert.DoesNotContain(Inside<TextBlock>(window), t => t.IsVisible && t.Text.StartsWith("No tokens"));
        }
        window.Close();
    });

    [Fact]
    public void The_title_scrolls_away_in_a_low_window_and_keeps_the_keyboard() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = await Usage(model);
        SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle);
        var (header, more, scroller) = ((FrameworkElement)window.FindName("Header"), (Button)window.FindName("MoreButton"), (ScrollViewer)window.FindName("Scroller"));
        more.Focus();
        foreach (var height in new[] { 300, 700 })
        {
            window.Height = height;
            await Counted(window, model);
            Assert.Equal((height == 300, true, more), (scroller.IsAncestorOf(header), more.IsVisible, Keyboard.FocusedElement));
        }
        window.Close();
    });

    private static TokenUse Used(DateTimeOffset at, long output, string chat = "a") => new(at, "claude-opus-5-6", @"C:\work\shop", chat, 0, 0, 0, 0, output);

    [Fact]
    public void Coming_back_to_the_page_counts_what_is_new_and_nothing_jumps() => OnWindowThread(async () =>
    {
        // One account can't be read, so its message is on screen before and after.
        var (clock, backend) = (new Clock(), new FakeBackend { TokenProblem = new IOException("In use.") });
        void Use(int replies) => backend.Tokens["default"] = Enumerable.Range(0, replies).Select(i => Used(clock.Now.AddMinutes(-1 - i), 1000, $"s{i}")).ToList();
        Use(20);
        IReadOnlyList<Account> listed = backend.Accounts().Where(a => a.Provider == Provider.Claude && a.Name != "new").ToList();
        var model = new TokensModel(backend, () => listed, () => clock.Now, default) { Split = SplitBy.Chat };
        var window = await Usage(model);
        var (page, scroller) = (window.PageAs<TokensPage>(), (ScrollViewer)window.FindName("Scroller"));
        async Task Return()
        {
            page.Visibility = Visibility.Collapsed;
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            page.Visibility = Visibility.Visible;
            await Counted(window, model);
        }
        var counts = backend.Counts.Count;
        // Not each time someone looks at another page.
        await Return();
        Assert.Equal(counts, backend.Counts.Count);

        scroller.ScrollToVerticalOffset(300);
        await Counted(window, model);
        var before = (scroller.VerticalOffset, scroller.ExtentHeight, scroller.ViewportHeight);
        Assert.Equal((300.0, true), (scroller.VerticalOffset, model.Problem.Length > 0));
        var seen = new HashSet<(double, double, double)>();
        backend.Counting = _ => window.Dispatcher.Invoke(() => { window.UpdateLayout(); seen.Add((scroller.VerticalOffset, scroller.ExtentHeight, scroller.ViewportHeight)); }, DispatcherPriority.ApplicationIdle);
        clock.Now = clock.Now.AddMinutes(10);
        Use(21);
        await Return();
        Assert.Equal(counts + 2, backend.Counts.Count);
        Assert.Equal("21 K", model.Total);
        Assert.Equal(before, Assert.Single(seen));
        Assert.Equal(before, (scroller.VerticalOffset, scroller.ExtentHeight, scroller.ViewportHeight));

        // Another account is counted at once.
        backend.Counting = null;
        var other = listed[0] with { Name = "other", DataDir = listed[0].DataDir + "-other" };
        backend.Tokens["other"] = [Used(clock.Now.AddMinutes(-1), 9000)];
        listed = [.. listed, other];
        await Return();
        Assert.Equal("30 K", model.Total);
        Assert.Contains(model.AccountChoices, a => a.Value == "Claude: other");
        window.Close();
    });

    [Fact]
    public void An_empty_page_stays_as_it_is_while_it_is_counted_again() => OnWindowThread(async () =>
    {
        var (clock, backend) = (new Clock(), new FakeBackend());
        var model = new TokensModel(backend, backend.Accounts, () => clock.Now, default);
        var window = await Usage(model);
        var seen = new List<(bool, bool, bool)>();
        backend.Counting = _ => seen.Add((model.IsEmpty, model.HasNoPlans, model.IsFirstCount));
        clock.Now = clock.Now.AddHours(1);
        await model.ComeBackAsync();
        Assert.NotEmpty(seen);
        Assert.All(seen, s => Assert.Equal((true, true, false), s));
        window.Close();
    });

    [Fact]
    public void In_high_contrast_columns_are_in_one_piece_without_a_legend() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = await Usage(model);
        var (page, legend) = (window.PageAs<TokensPage>(), (UIElement)window.FindName("Legend"));
        Assert.Equal((System.Windows.Data.BindingStatus.Active, SystemParameters.HighContrast), (page.GetBindingExpression(TokensPage.IsPlainProperty).Status, page.IsPlain));
        var column = Inside<TokenColumn>(window).First(c => c.Bar!.Parts.Count == 2);
        AppColours.Dress(window.Resources, isDark: false, isHighContrast: false);
        await Counted(window, model);
        // The first is what answers the mouse.
        int Pieces() => VisualTreeHelper.GetDrawing(column).Children.Count - 1;
        foreach (var plain in new[] { false, true })
        {
            page.IsPlain = plain;
            await Counted(window, model);
            Assert.Equal((!plain, plain ? 1 : 2), (legend.IsVisible, Pieces()));
            Assert.Matches(@"\(Claude \$.+, ChatGPT \$.+\)$", (string)column.ToolTip);
        }
        window.Close();
    });

    [Theory]
    [InlineData(450)]
    [InlineData(900)]
    public void Alt_and_E_reaches_Export_at_any_width(double width) => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = await Usage(model, width);
        Assert.Equal(width < 520, window.PageAs<TokensPage>().IsNarrow);
        // With a second button for the letter, Alt goes from one to the other and presses neither. Export would open a dialog.
        var second = new Button();
        ((Panel)window.FindName("Inside")).Children.Add(second);
        AccessKeyManager.Register("E", second);
        await Counted(window, model);
        var reached = new List<object>();
        for (var i = 0; i < 2; i++)
        {
            AccessKeyManager.ProcessKey(PresentationSource.FromVisual(window), "E", false);
            reached.Add(FocusManager.GetFocusedElement(window));
        }
        Assert.Contains(window.FindName("ExportButton"), reached);
        window.Close();
    });

    [Fact]
    public void One_way_to_split_is_always_chosen() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default) { Split = SplitBy.Model };
        var window = await Usage(model);
        var choice = (ListBox)window.FindName("SplitChoice");
        // What a click with Ctrl on the chosen one does.
        ((ListBoxItem)choice.SelectedItem).IsSelected = false;
        await Counted(window, model);
        Assert.Equal((SplitBy.Model, SplitBy.Model), ((SplitBy)choice.SelectedValue, model.Split));
        // And it still listens.
        choice.SelectedIndex = 2;
        await Counted(window, model);
        Assert.Equal(SplitBy.Project, model.Split);
        model.Split = SplitBy.Account;
        Assert.Equal(0, choice.SelectedIndex);
        window.Close();
    });

    [Fact]
    public void Figures_close_up_when_the_budget_goes_on_another_tab() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Choices = new() { Budget = new(80, "USD") } };
        backend.Tokens["work"] = [Used(DateTimeOffset.Now, 1000)];
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = await Usage(model);
        var page = window.PageAs<TokensPage>();
        Assert.Equal(4, page.FigureColumns);
        foreach (var (budget, columns) in new[] { ("", 3), ("50", 4) })
        {
            await Choose(window, "PlansTab");
            model.MonthBudget.Text = budget;
            model.MonthBudget.Save();
            await Counted(window, model);
            await Choose(window, "OverviewTab");
            Assert.Equal(columns, page.FigureColumns);
        }
        window.Close();
    });

    [Fact]
    public void Plans_share_one_scale_and_one_far_above_does_not_squash_the_others()
    {
        static PlanLine Line(double? times) => new("x", "", "") { Times = times };
        var lines = PlanValue.OnOneScale([Line(0.68), Line(2.51), Line(1.12), Line(null), Line(0)]);
        Assert.All(lines, l => Assert.Equal(3, l.Scale));
        Assert.Equal([(68, 100, false), (251, 100, false), (112, 100, false), (0, 100, false), (0, 100, false)],
            lines.Select(l => PlanBar.Places(300, l)).Select(p => (Math.Round(p.End, 6), Math.Round(p.Price, 6), p.GoesOn)));
        // The price of the plan is on the scale, also when everyone used little.
        Assert.Equal(1.5, PlanValue.OnOneScale([Line(0.01)]).Single().Scale);
        Assert.Equal(2, PlanBar.Places(300, PlanValue.OnOneScale([Line(0.0001)]).Single()).End);

        lines = PlanValue.OnOneScale([Line(0.68), Line(120)]);
        var (small, large) = (PlanBar.Places(300, lines[0]), PlanBar.Places(300, lines[1]));
        Assert.Equal((68, 100, false), (Math.Round(small.End, 6), small.Price, small.GoesOn));
        // It leaves room for its arrow.
        Assert.Equal((290, 100, true), (large.End, large.Price, large.GoesOn));
        Assert.EndsWith(". The bar ends at 300%", lines[1].Spoken);
        Assert.Empty(PlanValue.OnOneScale([]));
    }

    [Fact]
    public async Task A_limit_shows_what_is_left_or_used_as_last_read()
    {
        var (clock, backend) = (new Clock(), new FakeBackend());
        backend.Limits["work"] = [new("5-hour", 8, clock.Now.AddHours(3), TimeSpan.FromHours(5)), new("Weekly", 72, clock.Now.AddDays(3), TimeSpan.FromDays(7))];
        backend.Tokens["work"] = [Used(clock.Now, 1000)];
        var main = new MainModel(backend, () => clock.Now);
        await main.LoadAsync();
        await main.RefreshAsync();
        var model = main.Tokens();
        await model.CountAsync();
        var reads = backend.Reads.Count;
        (string, double, string, string)[] Lines() => model.SinceReset.Select(l => (l.Limit, l.Read!.Bar, l.LimitText, l.Tokens)).ToArray();
        Assert.Equal([("5-hour", 8, "Low: 8% left", "1 K"), ("Weekly", 72, "72% left", "1 K")], Lines());
        Assert.StartsWith("Claude: work, Weekly limit, 72% left, even use would be at ", model.SinceReset[1].LimitSpoken);
        // As chosen in Settings, once the page looks again.
        main.ShowUsed = true;
        await model.LookAgainAsync();
        Assert.Equal([("5-hour", 92, "Low: 92% used", "1 K"), ("Weekly", 28, "28% used", "1 K")], Lines());
        // The same reading is not added up each minute.
        var shown = model.SinceReset;
        clock.Now = clock.Now.AddMinutes(1);
        await model.LookAgainAsync();
        Assert.Same(shown, model.SinceReset);
        // A new reading changes only the bars. The rows of the other lists stay, with the place somebody has in them.
        var (lines, pace) = (model.Lines, model.SinceReset[1].Read!.Pace);
        await main.RefreshAsync(asked: true);
        await model.LookAgainAsync();
        Assert.Same(lines, model.Lines);
        Assert.NotEqual(pace, model.SinceReset[1].Read!.Pace);
        Assert.Same(model.SinceReset[1], model.LimitGroups[0].Lines[1]);
        reads = backend.Reads.Count;
        // An old one says when it was read, beside the number.
        var read = Wording.At(clock.Now, clock.Now.AddHours(2));
        clock.Now = clock.Now.AddHours(2);
        await model.LookAgainAsync();
        Assert.Equal($"28% used as of {read}", model.SinceReset[1].LimitText);
        Assert.Equal(reads, backend.Reads.Count);
    }

    [Fact]
    public void A_limit_that_is_not_known_says_so_without_a_bar() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var now = DateTimeOffset.Now;
        var model = new TokensModel(backend, backend.Accounts, () => now, default, () => [new(backend.Accounts()[0], "5-hour", now.AddHours(-1), now.AddHours(4))]);
        var window = await Usage(model);
        await Choose(window, "LimitsTab");
        var card = (Border)window.FindName("ResetCard");
        Assert.Contains(Inside<TextBlock>(card), t => t.IsVisible && t.Text == "Not known");
        Assert.DoesNotContain(Inside<ProgressBar>(card), b => b.IsVisible);
        window.Close();
    });

    [Fact]
    public void The_budget_figure_is_named_as_what_was_used() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Choices = new() { Budget = new(80, "USD") } };
        backend.Tokens["work"] = [Used(DateTimeOffset.Now, 1_000_000)];
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = await Usage(model);
        Assert.Equal(["Used of this month’s budget", "$20.00", "25% of $80.00, all accounts together"], Inside<TextBlock>((UIElement)window.FindName("BudgetFigure")).Select(t => t.Text));
        window.Close();
    });

    [Theory]
    // The accent colour and the outline of an empty day on a card, in light and dark.
    [InlineData("#FF00678F", "#51000000", "#FFFBFBFB")]
    [InlineData("#FF4CDDF7", "#3FFFFFFF", "#FF2B2B2B")]
    public void A_day_with_little_use_stands_out_more_than_one_without(string accent, string track, string card) => OnWindowThread(async () =>
    {
        static Color Of(string text) => (Color)ColorConverter.ConvertFromString(text);
        var day = new DateOnly(2030, 5, 6);
        var grid = new ActivityGrid { Days = [new(day, TokenSum.Of([]), 0), new(day.AddDays(1), TokenSum.Of([]), 1), new(day.AddDays(2), TokenSum.Of([]), 4)],
            Fill = new SolidColorBrush(Of(accent)), Track = new SolidColorBrush(Of(track)), Mark = Brushes.Transparent, Months = Brushes.Transparent };
        var back = new Border { Background = new SolidColorBrush(Of(card)), Child = grid, Width = 100, Height = 130 };
        back.Measure(new(100, 130));
        back.Arrange(new(0, 0, 100, 130));
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(100, 130, 96, 96, PixelFormats.Pbgra32);
        picture.Render(back);
        var offset = grid.TransformToAncestor(back).Transform(default);
        var places = ActivityGrid.Places.In(grid.ActualWidth, 3);
        double Light(int x, int y)
        {
            var pixel = new byte[4];
            picture.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            static double Part(byte b) => b / 255.0 is var c && c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            return 0.2126 * Part(pixel[2]) + 0.7152 * Part(pixel[1]) + 0.0722 * Part(pixel[0]);
        }
        double Contrast(int which, bool edge)
        {
            var place = places.Of(which);
            var at = Light((int)(offset.X + place.X + place.Width / 2), (int)(offset.Y + place.Y + (edge ? 0.5 : place.Height / 2)));
            var around = Light(99, 129);
            return (Math.Max(at, around) + 0.05) / (Math.Min(at, around) + 0.05);
        }
        Assert.InRange(Contrast(1, edge: true), 3, 21);
        Assert.True(Contrast(1, edge: true) > Contrast(0, edge: true) + 1);
        // Little and much still differ.
        Assert.True(Contrast(2, edge: false) > Contrast(1, edge: false) + 1);
        await Task.CompletedTask;
    });

    [Fact]
    public void The_first_count_says_that_it_is_running() => OnWindowThread(async () =>
    {
        var backend = new FirstTime();
        var model = new TokensModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var window = new PageWindow(new TokensPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        for (var i = 0; i < 100 && !model.IsFirstCount; i++) await Task.Delay(20);
        await Task.Delay(100);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Contains(Inside<TextBlock>(window), t => t.IsVisible && t.Text == "Counting the chats on this PC…");
        Assert.False(((UIElement)window.FindName("EmptyPart")).IsVisible);
        backend.Gate.Set();
        await Counted(window, model);
        Assert.Equal((false, true), (model.IsFirstCount, model.HasUse));
        window.Close();
    });

    /// Nothing was saved before.
    private sealed class FirstTime : DemoBackend, IBackend
    {
        public ManualResetEventSlim Gate { get; } = new(false);
        TokenCount IBackend.SavedTokens(Account account) => new([], default);
        TokenCount IBackend.CountTokens(Account account, IProgress<double> progress, CancellationToken cancel)
        {
            Gate.Wait(TimeSpan.FromSeconds(30), cancel);
            return CountTokens(account, progress, cancel);
        }
    }
}
