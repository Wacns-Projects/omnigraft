using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The person's own order, by dragging and by keyboard, and the tags of accounts.</summary>
public sealed partial class TokensWindowTests
{
    internal static FakeBackend Four() => new() { ChatGpts = { ["one"] = null, ["two"] = null, ["three"] = null, ["four"] = null }, Tags = { ["two"] = ("Client", "Berlin\nNight"), ["four"] = ("Berlin", null) } };
    private static AppGroup ChatGptIn(MainModel model) => model.Groups.Single(g => g.Provider == Provider.ChatGpt);
    private static string OrderIn(MainModel model) => string.Join(",", ChatGptIn(model).Rows.Where(r => r.IsExtra).Select(r => r.Name));

    [Fact]
    public void Accounts_move_past_the_one_that_is_on_screen() => OnWindowThread(async () =>
    {
        var model = new MainModel(Four());
        await model.LoadAsync();
        AccountRow Named(string name) => model.Rows.Single(r => r.Name == name);
        await model.MoveAsync(Named("three"), up: true);
        Assert.Equal("one,three,two,four", OrderIn(model));
        Assert.Equal("Place 2 of 4", Named("three").Placed);
        // Two quick presses are two places.
        await Task.WhenAll(model.MoveAsync(Named("three"), up: false), model.MoveAsync(Named("three"), up: false));
        Assert.Equal("one,two,four,three", OrderIn(model));
        await model.MoveAsync(Named("three"), up: false);
        Assert.Equal("one,two,four,three", OrderIn(model));
        await model.MoveAsync(Named("one"), up: true);
        Assert.Equal("one,two,four,three", OrderIn(model));
        // “four” is seen right after “two”, whatever is between them.
        await model.MoveAsync(Named("three"), up: true);
        model.Tag = "Berlin";
        Assert.Equal(["two", "four"], ChatGptIn(model).Listed.Select(r => r.Name));
        await model.MoveAsync(Named("four"), up: true);
        Assert.Equal("one,four,two,three", OrderIn(model));
        Assert.Equal("Place 1 of 2 shown", Named("four").Placed);
        // Sorted by something else, there is nothing to move.
        model.Sort = SortBy.LeastLeft;
        Assert.All(model.Rows, r => Assert.False(r.ShowsMove));
        await model.MoveAsync(Named("four"), up: false);
        Assert.Equal("one,four,two,three", OrderIn(model));
        Assert.Contains("My own order", model.SortNote);
    });

    [Fact]
    public void The_tray_menu_and_the_mini_window_follow_the_own_order() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend { ChatGpts = { ["alpha"] = "a|ONE@EXAMPLE.COM", ["beta"] = "b|TWO@EXAMPLE.COM" } });
        await model.LoadAsync();
        await model.RefreshAsync();
        List<string> InMenu()
        {
            using var menu = new System.Windows.Forms.ContextMenuStrip();
            Tray.Fill(menu.Items, model, () => { }, () => { });
            return menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Select(i => i.Text ?? "").Where(t => t.StartsWith("    ")).Select(t => t.Trim()).ToList();
        }
        List<string> InMini() => MiniLimits.Of(model).Select(a => a.Name).ToList();
        int At(List<string> all, string name) => all.FindIndex(t => t.Contains(name));
        Assert.True(At(InMenu(), "alpha") >= 0 && At(InMenu(), "alpha") < At(InMenu(), "beta"));
        Assert.True(At(InMini(), "alpha") >= 0 && At(InMini(), "alpha") < At(InMini(), "beta"));
        await model.MoveAsync(model.Rows.Single(r => r.Name == "beta"), up: true);
        // Neither the sorting nor a search of the big list changes them.
        (model.Sort, model.Search) = (SortBy.LeastLeft, "alpha");
        Assert.True(At(InMenu(), "beta") >= 0 && At(InMenu(), "beta") < At(InMenu(), "alpha"));
        Assert.True(At(InMini(), "beta") >= 0 && At(InMini(), "beta") < At(InMini(), "alpha"));
    });

    [Fact]
    public void An_account_that_cannot_be_moved_says_why_and_the_next_one_can() => OnWindowThread(async () =>
    {
        var backend = Four();
        var model = new MainModel(backend);
        await model.LoadAsync();
        backend.MoveProblem = new GraftException("The list is busy.");
        var row = model.Rows.Single(r => r.Name == "two");
        await model.MoveAsync(row, up: true);
        Assert.Contains("The list is busy.", model.Message);
        Assert.Equal("", row.Placed);
        backend.MoveProblem = null;
        await model.MoveAsync(row, up: true);
        Assert.Equal("two,one,three,four", OrderIn(model));
    });

    [Fact]
    public void Where_an_account_lands()
    {
        var rows = new[] { Account.Default(Provider.Claude) }.Concat(new[] { "a", "b", "c" }.Select(n => new Account { Provider = Provider.Claude, Name = n, DataDir = n, HomeDir = n })).Select(a => new AccountRow(a, true)).ToList();
        (string, bool)? Landing(int row, int index, bool after) => AccountDrag.Landing(rows, rows[row], index, after) is { } l ? (l.Beside.Name, l.After) : null;
        Assert.Equal(("a", false), Landing(3, 1, false));
        Assert.Equal(("c", true), Landing(1, 3, true));
        // Nothing would change.
        Assert.Null(Landing(2, 1, true));
        Assert.Null(Landing(2, 2, false));
        Assert.Null(Landing(2, 3, false));
        // The app's own account stays first.
        Assert.Equal((rows[0].Name, true), Landing(3, 0, false));
        Assert.Null(Landing(1, 0, false));

        Rect[] list = [new(0, 0, 100, 40), new(0, 40, 100, 40), Rect.Empty];
        Assert.Equal((1, false, false), AccountDrag.SpotAt(list, new(0, 0, 300, 300), new(50, 45)));
        Assert.Equal((1, true, false), AccountDrag.SpotAt(list, new(0, 0, 300, 300), new(50, 75)));
        Assert.Equal((1, true, false), AccountDrag.SpotAt(list, new(0, 0, 300, 300), new(50, 95)));
        Assert.Null(AccountDrag.SpotAt(list, new(0, 0, 300, 300), new(50, 200)));
        Assert.Null(AccountDrag.SpotAt([Rect.Empty], new(0, 0, 300, 300), new(0, 0)));
        Rect[] cards = [new(0, 0, 100, 90), new(100, 0, 100, 90), new(0, 90, 100, 90)];
        Assert.Equal((1, false, true), AccountDrag.SpotAt(cards, new(0, 0, 300, 300), new(120, 80)));
        Assert.Equal((0, true, true), AccountDrag.SpotAt(cards, new(0, 0, 300, 300), new(80, 5)));

        // Only what can be seen is a place: of the middle row the upper edge, and the last one is below the view.
        Rect[] cut = [new(0, 0, 100, 40), new(0, 40, 100, 40), new(0, 80, 100, 40)];
        Rect view = new(0, 0, 100, 65);
        Assert.Equal((1, false, false), AccountDrag.SpotAt(cut, view, new(50, 62)));
        Assert.Equal((1, false, false), AccountDrag.SpotAt(cut, view, new(50, 500)));
        Assert.Equal((0, true, false), AccountDrag.SpotAt(cut, view, new(50, -500), stay: 1));
        // The line on the very edge would be cut off, and one row that fills the view has no edge in it.
        Assert.Equal((0, true, false), AccountDrag.SpotAt(cut, new(0, 0, 100, 90), new(50, -500)));
        Assert.Null(AccountDrag.SpotAt([new(0, -50, 100, 400)], view, new(50, 30)));
        Assert.Null(AccountDrag.SpotAt([new(0, 80, 100, 40)], view, new(50, 64)));
        // Of a card, enough of its side.
        Assert.Equal((1, true, true), AccountDrag.SpotAt(cards, new(0, 0, 200, 100), new(190, 400)));
    }

    [Theory]
    [InlineData(nameof(Layout.Full))]
    [InlineData(nameof(Layout.Cards))]
    [InlineData(nameof(Layout.Cards), 450)]
    [InlineData(nameof(Layout.Lines))]
    public void An_account_is_dragged_to_another_place(string name, int width = 1180) => OnWindowThread(async () =>
    {
        var layout = Enum.Parse<Layout>(name);
        var (model, window) = await OpenFrame(Four(), width, 1600, before: m => m.Layout = layout);
        var (page, group) = (window.Accounts, ChatGptIn(model));
        // In a narrow window the cards stand below each other.
        var upright = layout == Layout.Cards && width > 1000;
        Assert.Equal(upright, layout == Layout.Cards && page.CardColumns > 1);
        AccountRow Named(string its) => model.Rows.Single(r => r.Name == its);
        Point At(AccountRow row, bool late)
        {
            var list = Inside<ItemsControl>(page).First(i => i.ItemsSource == group.Listed);
            var its = (UIElement)list.ItemContainerGenerator.ContainerFromItem(row);
            var scroller = (ScrollViewer)page.FindName("Scroller");
            return its.TransformToAncestor(scroller).Transform(upright ? new(its.RenderSize.Width * (late ? 0.8 : 0.2), its.RenderSize.Height / 2) : new(50, its.RenderSize.Height * (late ? 0.8 : 0.2)));
        }
        var (one, four) = (Named("one"), Named("four"));
        var from = At(four, false);
        page.Drag.Press(four, from);
        // A hand is never quite still.
        page.Drag.Over(from + new Vector(2, 2));
        Assert.Null(page.Drag.Dragged);
        page.Drag.Over(At(one, false));
        Assert.Equal(((four, true), (one, false)), ((page.Drag.Dragged!, four.IsDragged), page.Drag.Spot!.Value));
        Assert.Equal(upright ? Drop.Left : Drop.Above, one.Drop);
        await Settle(window);
        Assert.True(Inside<FrameworkElement>(page).Single(e => e.Name == "Landing" && e.DataContext == one).IsVisible);
        page.Drag.Over(At(one, true));
        Assert.Equal(upright ? Drop.Right : Drop.Below, one.Drop);
        await Settle(window);
        var (mark, line) = (Inside<FrameworkElement>(page).Single(e => e.Name == "Landing" && e.DataContext == one), Inside<FrameworkElement>(page).Single(e => e.Name == "Line" && e.DataContext == one));
        // At the edge of the row or card, also when that is higher than what is in it.
        Assert.InRange(upright ? mark.TranslatePoint(default, line).X - line.ActualWidth : mark.TranslatePoint(default, line).Y - line.ActualHeight, -4, 8);
        // Among those of another app there is no place for it.
        page.Drag.Over(new(50, -500));
        Assert.True(page.Drag.Spot is null && one.Drop == Drop.None);
        await page.Drag.DropAsync();
        Assert.Equal(("one,two,three,four", false), (OrderIn(model), four.IsDragged));

        page.Drag.Press(four, from);
        page.Drag.Over(At(one, true));
        Press(window, page, Key.Escape);
        Assert.True(page.Drag.Dragged is null && one.Drop == Drop.None && !four.IsDragged);
        await page.Drag.DropAsync();
        Assert.Equal("one,two,three,four", OrderIn(model));

        page.Drag.Press(four, from);
        page.Drag.Over(At(one, true));
        await page.Drag.DropAsync();
        Assert.Equal(("one,four,two,three", Drop.None), (OrderIn(model), one.Drop));

        // The mouse on the row begins it, but on a button of the row it doesn't.
        void Down(UIElement on) => on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
        page.UpdateLayout();
        Down(DetailsOf(window, four));
        page.Drag.Over(new(-900, -900));
        Assert.Null(page.Drag.Dragged);
        Down(Inside<TextBlock>(page).First(t => t.IsVisible && t.DataContext == four && t.Text == four.Name));
        page.Drag.Over(new(-900, -900));
        Assert.Same(four, page.Drag.Dragged);
        page.Drag.Cancel();

        // Not the app's own account, and not while the list is sorted by something else.
        var own = model.Rows.First(r => !r.IsExtra);
        page.Drag.Press(own, from);
        page.Drag.Over(At(one, true));
        Assert.Null(page.Drag.Dragged);
        model.Sort = SortBy.LeastLeft;
        page.Drag.Press(four, from);
        page.Drag.Over(At(one, true));
        Assert.Null(page.Drag.Dragged);
        window.Close();
    });

    [Fact]
    public void The_keyboard_moves_an_account_stays_with_it_and_its_place_is_read_out() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Four());
        var (page, row, told) = (window.Accounts, model.Rows.Single(r => r.Name == "three"), new List<string>());
        void Hear(string text) => told.Add(text);
        MainWindow.Told += Hear;
        Assert.NotNull(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(page));
        try
        {
            DetailsOf(window, row).Focus();
            await page.MoveHeldAsync(up: true);
            await Settle(window);
            Assert.Equal("one,three,two,four", OrderIn(model));
            Assert.Same(DetailsOf(window, row), HeldIn(window));
            Assert.Equal("three: place 2 of 4", Assert.Single(told));
            // In the details, the button stays and the place stands under it.
            page.Choose(row);
            await Settle(window);
            Button Up() => LinesIn(page.Pane).Single(b => ((ActionLine)b.DataContext).Text == "Move up");
            Up().Focus();
            Up().RaiseEvent(new(ButtonBase.ClickEvent));
            await Until(window, () => row.Placed == "Place 1 of 4");
            await Settle(window);
            Assert.Same(Up(), HeldIn(window));
            Assert.Contains(Inside<TextBlock>(page.Pane), t => t.IsVisible && t.Text == "Place 1 of 4");
            Assert.Equal(["Alt+Up", "Alt+Down"], page.MenuFor(row).Items.OfType<MenuItem>().Select(i => i.InputGestureText).Where(k => k.Length > 0));
        }
        finally { MainWindow.Told -= Hear; }
        window.Close();
    });

    [Fact]
    public void The_list_shows_only_accounts_with_a_tag() => OnWindowThread(async () =>
    {
        var backend = Four();
        var (model, window) = await OpenFrame(backend);
        Assert.Equal(["#Berlin", "#Client", "#Night"], model.ShownChoices.Select(c => c.Key).Where(k => k[0] == '#'));
        var choice = (ComboBox)window.Accounts.FindName("FilterChoice");
        choice.SelectedValue = "#Berlin";
        Assert.Equal(["two", "four"], model.Rows.Where(r => r.IsMatch).Select(r => r.Name));
        Assert.True(model.LeavesOut);
        var choices = model.ShownChoices;
        // Another reading makes no new list, which would close an open box.
        await model.LoadAsync();
        await Settle(window);
        Assert.Same(choices, model.ShownChoices);
        Assert.Equal("#Berlin", choice.SelectedValue);
        model.Search = "#client";
        Assert.Equal(["two"], model.Rows.Where(r => r.IsMatch).Select(r => r.Name));
        model.Search = "nobody";
        Assert.True(model.FindsNothing);
        model.ShowAll();
        Assert.Equal(("All", false), (model.Shown, model.LeavesOut));
        // When the last account with the tag has it no more, everything is there again.
        choice.SelectedValue = "#Night";
        backend.Tags.Remove("two");
        await model.LoadAsync();
        await Settle(window);
        Assert.Equal(("All", "All"), (model.Shown, choice.SelectedValue));
        Assert.All(model.Rows, r => Assert.True(r.IsMatch));
        window.Close();
    });

    [Fact]
    public void Tags_stay_on_one_line_and_say_how_many_more_there_are() => OnWindowThread(async () =>
    {
        var chips = new TagChips { Tags = ["Client", "Berlin", "Night shift", "Agency for translations"], HorizontalAlignment = HorizontalAlignment.Left };
        var window = new Window { Content = chips, Width = 900, Height = 200, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        await Settle(window);
        var (height, all) = (chips.ActualHeight, chips.ActualWidth);
        Assert.Equal(4, chips.Fit);
        List<string> Shown() => Inside<Border>(chips).Where(b => b.Opacity > 0 && b.ActualWidth > 0).Select(b => ((TextBlock)b.Child).Text).ToList();
        chips.MaxWidth = all - 20;
        await Settle(window);
        Assert.Equal(["Client", "Berlin", "Night shift", "+1"], Shown());
        Assert.True(Inside<TextBlock>(chips).Single(t => t.Text == "+1").ActualWidth > 0);
        chips.MaxWidth = 60;
        await Settle(window);
        Assert.Equal((1, "+3", height), (chips.Fit, Shown()[^1], chips.ActualHeight));
        Assert.True(chips.ActualWidth <= 60);
        Assert.Equal("Tags: Client, Berlin, Night shift, Agency for translations", System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(chips).GetName());
        chips.Tags = [];
        Assert.False(chips.IsVisible);
        window.Close();
    });

    [Fact]
    public void The_number_of_further_tags_is_readable_in_the_list() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new DemoBackend { HasMany = true });
        await Until(window, () => model.Rows.Any(r => r.Tags.Count > 4 && r.HasLimits));
        var numbers = Inside<TextBlock>(window.Accounts).Where(t => t.IsVisible && t.Text.StartsWith('+') && VisualTreeHelper.GetParent(t) is Border { Opacity: > 0, Child: TextBlock }).ToList();
        Assert.NotEmpty(numbers);
        Assert.All(numbers, t => Assert.True(((Border)VisualTreeHelper.GetParent(t)).ActualWidth >= t.ActualWidth + 12 && t.ActualWidth > 5, $"{t.Text}: {t.ActualWidth}"));
        window.Close();
    });

    [Fact]
    public void Tags_are_typed_or_chosen_and_all_of_them_are_in_the_details() => OnWindowThread(async () =>
    {
        var backend = Four();
        backend.Tags["one"] = ("Smith, Jones & Co", null);
        var (model, window) = await OpenFrame(backend);
        var row = model.Rows.Single(r => r.Name == "one");
        var dialog = new DetailsDialog(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        dialog.Show();
        await Settle(dialog);
        var box = (TextBox)dialog.FindName("TagsBox");
        Assert.Equal("Smith, Jones & Co", box.Text);
        var known = Inside<Button>(dialog).Single(b => AutomationProperties.GetName(b) == "Add the tag Night");
        known.RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(dialog);
        Assert.Equal("Smith, Jones & Co, Night", box.Text);
        Assert.Same(box, HeldIn(dialog));
        Assert.DoesNotContain(Inside<Button>(dialog), b => AutomationProperties.GetName(b) == "Add the tag Night");
        Inside<Button>(dialog).Single(b => b.IsDefault).RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => row.Tags.Count == 2);
        Assert.Equal(["Smith, Jones & Co", "Night"], row.Tags);
        window.Accounts.Choose(row);
        await Settle(window);
        Assert.Contains(Inside<TextBlock>(window.Accounts.Pane), t => t.IsVisible && t.Text == "Tags: Smith, Jones & Co, Night");
        Assert.Contains("Smith, Jones & Co, Night", row.Spoken);
        window.Close();
    });

    /// As the mouse does it: first on the way down to what is under it, and then on the way up unless something has taken it.
    private static void MouseButtonOn(UIElement on, bool down, StylusDevice? finger = null)
    {
        foreach (var half in down ? new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent } : [Mouse.PreviewMouseUpEvent, Mouse.MouseUpEvent])
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left, finger) { RoutedEvent = half };
            on.RaiseEvent(e);
            if (e.Handled) return;
        }
    }

    private static UIElement NameIn(MainWindow window, AccountRow row) => Inside<TextBlock>(window.Accounts).First(t => t.IsVisible && t.DataContext == row && t.Text == row.Name);

    [Fact]
    public void Only_a_press_that_began_on_a_row_chooses_it_and_no_cancelled_drag() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Four(), 1180, 1600);
        var page = window.Accounts;
        var (one, four) = (model.Rows.Single(r => r.Name == "one"), model.Rows.Single(r => r.Name == "four"));
        foreach (var cancel in new Action[] { () => Press(window, page, Key.Escape), page.Drag.Cancel, () => model.Sort = SortBy.LeastLeft })
        {
            MouseButtonOn(NameIn(window, four), down: true);
            page.Drag.Over(new(-900, -900));
            Assert.Same(four, page.Drag.Dragged);
            cancel();
            page.Drag.Over(new(-800, -900));
            Assert.Null(page.Drag.Dragged);
            MouseButtonOn(NameIn(window, one), down: false);
            MouseButtonOn(NameIn(window, four), down: false);
            Assert.Null(page.Chosen);
        }
        // Sorted, nothing can be dragged, but a click still chooses. So it does with the app's own account.
        foreach (var row in new[] { four, model.Rows.First(r => !r.IsExtra) })
        {
            MouseButtonOn(NameIn(window, row), down: true);
            MouseButtonOn(NameIn(window, row), down: false);
            Assert.Same(row, page.Chosen);
            page.Choose(null);
        }
        model.Sort = SortBy.MyOrder;
        await Settle(window);
        // Begun on a button, on another row, or on nothing at all.
        MouseButtonOn(DetailsOf(window, four), down: true);
        MouseButtonOn(NameIn(window, four), down: false);
        MouseButtonOn(NameIn(window, one), down: true);
        MouseButtonOn(NameIn(window, four), down: false);
        MouseButtonOn(NameIn(window, one), down: true);
        MouseButtonOn((UIElement)page.FindName("List"), down: true);
        MouseButtonOn(NameIn(window, one), down: false);
        MouseButtonOn(NameIn(window, four), down: false);
        Assert.Null(page.Chosen);
        MouseButtonOn(NameIn(window, four), down: true);
        MouseButtonOn(NameIn(window, four), down: false);
        Assert.Same(four, page.Chosen);
        window.Close();
    });

    [Fact]
    public void A_finger_scrolls_the_list_and_chooses_but_moves_no_account() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Four(), 1180, 500);
        var (page, four) = (window.Accounts, model.Rows.Single(r => r.Name == "four"));
        Assert.Equal(PanningMode.VerticalOnly, ((ScrollViewer)page.FindName("Scroller")).PanningMode);
        // Only that there is one counts, and none can be had without a screen that is touched.
        var finger = (StylusDevice)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(StylusDevice));
        MouseButtonOn(NameIn(window, four), down: true, finger);
        page.Drag.Over(new(-900, -900));
        Assert.Null(page.Drag.Dragged);
        // The list went along with the finger.
        ((ScrollViewer)page.FindName("Scroller")).ScrollToVerticalOffset(60);
        await Settle(window);
        MouseButtonOn(NameIn(window, four), down: false, finger);
        Assert.Null(page.Chosen);
        MouseButtonOn(NameIn(window, four), down: true, finger);
        MouseButtonOn(NameIn(window, four), down: false, finger);
        Assert.Same(four, page.Chosen);
        window.Close();
    });

    [Theory]
    [InlineData(nameof(Layout.Full))]
    [InlineData(nameof(Layout.Lines))]
    public void An_account_lands_only_where_the_line_can_be_seen(string name) => OnWindowThread(async () =>
    {
        var backend = Four();
        for (var i = 10; i < 30; i++) backend.ChatGpts["more" + i] = null;
        var (model, window) = await OpenFrame(backend, 1180, 600, before: m => m.Layout = Enum.Parse<Layout>(name));
        var (page, scroller) = (window.Accounts, (ScrollViewer)window.Accounts.FindName("Scroller"));
        var row = model.Rows.Single(r => r.Name == "more20");
        page.Drag.Press(row, new(50, 50));
        var seen = 0;
        for (var at = 0; at <= scroller.ScrollableHeight; at += 37)
        {
            scroller.ScrollToVerticalOffset(at);
            await Settle(window);
            // Far above and below the window, at its edges, and in the middle.
            foreach (var y in new[] { -400, 1, scroller.ViewportHeight / 2, scroller.ViewportHeight - 1, scroller.ViewportHeight + 400 })
            {
                page.Drag.Over(new(60, y));
                if (page.Drag.Spot is null) continue;
                page.UpdateLayout();
                var line = Inside<FrameworkElement>(page).Single(e => e.Name == "Landing" && e.IsVisible);
                Assert.InRange(line.TranslatePoint(default, scroller).Y, 0, scroller.ViewportHeight - line.ActualHeight);
                seen++;
            }
        }
        Assert.True(seen > 20, $"{seen}");
        page.Drag.Cancel();
        window.Close();
    });

    [Fact]
    public void Alt_and_an_arrow_move_the_account_whose_menu_is_open() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Four(), 1180, 1600);
        var page = window.Accounts;
        AccountRow Named(string name) => model.Rows.Single(r => r.Name == name);
        ContextMenu MenuOf(string name) => page.OpenMenu(Inside<FrameworkElement>(page).Single(e => e.Name == "Line" && e.DataContext == Named(name)), byKeyboard: false);
        void KeyOn(UIElement on, Key key, bool down = true)
        {
            foreach (var half in down ? new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent } : [Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent])
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on)!, 0, key) { RoutedEvent = half };
                // As with every key while Alt is held.
                typeof(KeyEventArgs).GetMethod("MarkSystem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(e, null);
                on.RaiseEvent(e);
                if (e.Handled) return;
            }
        }
        void Alt(bool held)
        {
            var keys = new byte[256];
            if (held) keys[0x12] = keys[0xA4] = 0x80;
            SetKeyboardState(keys);
        }
        try
        {
            DetailsOf(window, Named("two")).Focus();
            Assert.Same(Named("two"), HeldIn(window) is FrameworkElement held ? held.DataContext : null);
            // In the menu itself.
            var menu = MenuOf("four");
            Alt(true);
            KeyOn(menu, Key.Up);
            await Until(window, () => OrderIn(model) != "one,two,three,four");
            Assert.Equal(("one,two,four,three", false), (OrderIn(model), menu.IsOpen));
            Alt(false);
            KeyOn(DetailsOf(window, Named("two")), Key.LeftAlt, down: false);

            // Alt has closed the menu, and the keyboard is back at “two”.
            menu = MenuOf("four");
            Alt(true);
            menu.IsOpen = false;
            await Settle(window);
            KeyOn(DetailsOf(window, Named("two")), Key.Up);
            await Until(window, () => OrderIn(model) != "one,two,four,three");
            Assert.Equal("one,four,two,three", OrderIn(model));
            // Until it is let go.
            KeyOn(DetailsOf(window, Named("two")), Key.LeftAlt, down: false);
            KeyOn(DetailsOf(window, Named("two")), Key.Down);
            await Until(window, () => OrderIn(model) != "one,four,two,three");
            Assert.Equal("one,four,three,two", OrderIn(model));

            // Let go in another window, and pressed again here.
            menu = MenuOf("four");
            menu.IsOpen = false;
            await Settle(window);
            KeyOn(DetailsOf(window, Named("two")), Key.LeftAlt);
            KeyOn(DetailsOf(window, Named("two")), Key.Up);
            await Until(window, () => OrderIn(model) != "one,four,three,two");
            Assert.Equal("one,four,two,three", OrderIn(model));
        }
        finally { Alt(false); }
        window.Close();
    });

    private static async Task<(DetailsDialog Dialog, TextBox Tags, Button Save)> DetailsFor(MainModel model, AccountRow row)
    {
        var dialog = new DetailsDialog(null, model, row) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        dialog.Show();
        await Settle(dialog);
        return (dialog, (TextBox)dialog.FindName("TagsBox"), (Button)dialog.FindName("Accept"));
    }

    [Fact]
    public void Tags_that_cannot_be_read_are_locked_and_say_so_until_they_can() => OnWindowThread(async () =>
    {
        var (backend, tags) = (Four(), ("Client", "Berlin\nNight"));
        // The list is from when the other tags couldn't be read.
        backend.Tags["two"] = ("Client", null);
        var (model, window) = await OpenFrame(backend);
        var row = model.Rows.Single(r => r.Name == "two");
        backend.Tags["two"] = tags;
        backend.TagsProblem = new GraftException("tags.json can’t be read.");
        var (dialog, box, save) = await DetailsFor(model, row);
        var says = (TextBlock)dialog.FindName("TagsProblem");
        await Until(window, () => says.IsVisible);
        Assert.Equal("tags.json can’t be read.", says.Text);
        // Beside the tags, and not where the answer to Save stands.
        Assert.InRange(says.TranslatePoint(default, box).Y, box.ActualHeight, box.ActualHeight + 20);
        Assert.True(box.IsReadOnly);
        Assert.DoesNotContain(Inside<Button>(dialog), b => b.IsVisible && AutomationProperties.GetName(b).StartsWith("Add the tag"));
        Assert.Same(dialog.FindName("NoteBox"), HeldIn(dialog));
        ((TextBox)dialog.FindName("NoteBox")).Text = "new note";
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => !dialog.IsVisible);
        Assert.Equal((null, null), backend.Described);
        Assert.Equal("new note", row.Note);

        (dialog, box, save) = await DetailsFor(model, row);
        says = (TextBlock)dialog.FindName("TagsProblem");
        await Until(window, () => says.IsVisible);
        backend.TagsProblem = null;
        // The person comes back from mending the file.
        typeof(Window).GetMethod("OnActivated", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(dialog, [EventArgs.Empty]);
        await Until(window, () => !box.IsReadOnly);
        Assert.Equal(("Client, Berlin, Night", false), (box.Text, says.IsVisible));
        box.Text += ", New";
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => !dialog.IsVisible);
        Assert.Equal(["Berlin", "Night", "New"], backend.Described!.Value.More);
        window.Close();
    });

    [Fact]
    public void Tags_that_were_not_changed_are_left_and_known_ones_are_taken_whole() => OnWindowThread(async () =>
    {
        var backend = Four();
        (backend.Tags["one"], backend.Tags["two"]) = (("Smith, Jones", null), ("Jones", "#1 client\nSmith"));
        var (model, window) = await OpenFrame(backend);
        var row = model.Rows.Single(r => r.Name == "two");
        var (dialog, box, save) = await DetailsFor(model, row);
        await Until(window, () => !box.IsReadOnly);
        // Typed and taken away again is no change.
        box.Text += ", x";
        box.Text = "Jones, #1 client, Smith";
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => !dialog.IsVisible);
        // Not even the first one is named, as another program can have changed it since.
        Assert.Equal((null, null), backend.Described);

        (dialog, box, save) = await DetailsFor(model, row);
        await Until(window, () => !box.IsReadOnly);
        Inside<Button>(dialog).Single(b => AutomationProperties.GetName(b) == "Add the tag Smith, Jones").RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(dialog);
        Assert.Equal("Jones, #1 client, Smith, Smith, Jones", box.Text);
        Assert.DoesNotContain(Inside<Button>(dialog), b => AutomationProperties.GetName(b) == "Add the tag Smith, Jones");
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => !dialog.IsVisible);
        Assert.Equal(["Jones", "#1 client", "Smith", "Smith, Jones"], row.Tags);
        window.Close();
    });
}
