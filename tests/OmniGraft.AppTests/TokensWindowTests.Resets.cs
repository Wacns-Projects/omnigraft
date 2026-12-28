using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task<(MainWindow, MainModel, ResetsBox)> Resets(IBackend? backend = null, double width = 1000, Func<DateTimeOffset>? now = null)
    {
        var model = new MainModel(backend ?? new DemoBackend(), now);
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        var window = new MainWindow(model) { Left = -20_000, Top = 0, Width = width, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        var page = (TokensPage)window.GoTo(Place.Usage)!;
        page.Tabs.SelectedItem = page.LimitsTab;
        await Idle(window);
        await Until(window, () => page.Resets!.IsVisible);
        return (window, model, page.Resets!);
    }

    [Fact]
    public void The_time_line_can_be_used_by_keyboard_and_tells_a_screen_reader_all_of_it() => OnWindowThread(async () =>
    {
        var (window, model, box) = await Resets();
        var rows = box.Lines.Items.Cast<ResetRow>().ToList();
        Assert.Equal(model.ResetRows().Select(r => r.Key), rows.Select(r => r.Key));
        Assert.Contains(rows, r => r.Marks.Count > 0);
        ListBoxItem Item(int i) => (ListBoxItem)box.Lines.ItemContainerGenerator.ContainerFromIndex(i);
        Item(0).Focus();
        await Idle(window);
        Item(0).RaiseEvent(Pressed(Item(0), Key.Down, Keyboard.KeyDownEvent));
        await Idle(window);
        Assert.Equal(1, box.Lines.SelectedIndex);
        // All of its dates stand below the one that is chosen.
        var texts = Inside<TextBlock>(Item(1)).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        Assert.All(rows[1].All, m => Assert.Contains(m.Words, texts));
        var peer = UIElementAutomationPeer.CreatePeerForElement(box.Lines);
        var names = peer.GetChildren().Select(c => c.GetName()).ToList();
        for (var i = 0; i < rows.Count; i++) Assert.All(rows[i].All, m => Assert.Contains(m.Words, names[i]));
        // Every sign says the same to the mouse, and what the signs mean is written.
        Assert.Equal(rows.SelectMany(r => r.Marks).Select(m => (object)m.Words), Inside<ResetSign>(box.Lines).Select(s => s.ToolTip));
        Assert.NotEmpty(box.KeyList.Items);
        // And stands where its time is.
        var track = Inside<ResetTrack>(box.Lines).First(t => t.Row!.Marks.Count > 0);
        Assert.Equal(box.Span, track.Span);
        var middle = Inside<ResetSign>(track).First().TranslatePoint(new(ResetSign.Side / 2, 0), track).X;
        Assert.Equal(ResetTrack.At(track.Row!.Marks[0].Moment, box.Span!.From, box.Span.To, track.ActualWidth), middle, 1.0);
        Assert.Contains(new PaletteLines(window, model).For("calendar").Lines, l => l.Name == "When limits reset");
        // A new minute keeps the choice and the keyboard.
        box.Show();
        await Idle(window);
        Assert.Equal((1, true), (box.Lines.SelectedIndex, box.Lines.IsKeyboardFocusWithin));
        window.Close();
    });

    [Fact]
    public void A_new_minute_moves_nothing_and_says_nothing_again() => OnWindowThread(async () =>
    {
        var (clock, backend) = (new Clock(), new FakeBackend());
        var now = clock.Now;
        void Left(double left) => backend.Limits["work"] = [new("5-hour", left, now.AddHours(3), TimeSpan.FromHours(5)), new("Weekly", 60, now.AddDays(3), TimeSpan.FromDays(7))];
        Subscription Plan(string name, int days) => new(Guid.NewGuid(), name, null, Every.Month, DateOnly.FromDateTime(now.DateTime).AddDays(days));
        Left(40);
        backend.Subscriptions = [Plan("Music", 4), Plan("Films", 5)];
        var (window, model, box) = await Resets(backend, now: () => clock.Now);
        await model.Subscriptions.LoadAsync();
        window.Height = 320;
        await Idle(window);
        DependencyObject up = box;
        while (up is not ScrollViewer) up = System.Windows.Media.VisualTreeHelper.GetParent(up);
        var page = (ScrollViewer)up;
        ListBoxItem Item(string name) => (ListBoxItem)box.Lines.ItemContainerGenerator.ContainerFromItem(box.Lines.Items.Cast<ResetRow>().Single(r => r.Name.Contains(name)));
        Item("work").Focus();
        Item("work").IsSelected = true;
        // As after a key, when WPF scrolls to what gets the keyboard.
        Item("work").RaiseEvent(Pressed(Item("work"), Key.LeftShift, Keyboard.KeyDownEvent));
        await Idle(window);
        // Until the line is out of sight, as the page still grows while its other parts are filled. Not ScrollToEnd, which would follow the end.
        Task Away(string name) => Until(window, () =>
        {
            page.ScrollToVerticalOffset(page.ScrollableHeight);
            page.UpdateLayout();
            return Item(name).TranslatePoint(new(0, Item(name).ActualHeight), page).Y <= 0;
        });
        await Away("work");
        var (at, focused, item) = (page.VerticalOffset, 0, Item("work"));
        box.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => focused++), true);
        ItemsControl[] lists = [box.Lines, box.KeyList, box.DayItems, box.UnknownList];
        object[] First() => [.. lists.Where(l => l.Items.Count > 0).Select(l => l.Items[0]!)];
        var first = First();

        clock.Now += TimeSpan.FromMinutes(1);
        box.Show();
        await Idle(window);
        Assert.Equal((at, 0), (page.VerticalOffset, focused));
        Assert.Same(item, Item("work"));
        Assert.All(first.Zip(First()), p => Assert.Same(p.First, p.Second));
        // The time line goes on all the same.
        Assert.Equal(clock.Now, box.Span!.From);

        // The same with a reading from before, which says from when it is.
        clock.Now += TimeSpan.FromMinutes(20);
        box.Show();
        await Idle(window);
        Assert.Contains("As of ", ((ResetRow)Item("work").DataContext).All[0].Words);
        var older = First();
        clock.Now += TimeSpan.FromMinutes(1);
        box.Show();
        await Idle(window);
        Assert.Equal((at, 0), (page.VerticalOffset, focused));
        Assert.All(older.Zip(First()), p => Assert.Same(p.First, p.Second));

        // Another figure changes only its own line.
        Left(30);
        clock.Now += TimeSpan.FromMinutes(5);
        await model.RefreshAsync(asked: true);
        box.Show();
        await Idle(window);
        Assert.Contains(Inside<TextBlock>(Item("work")), t => t.Text.Contains("30%"));
        Assert.Equal((at, 0, true, true), (page.VerticalOffset, focused, Item("work").IsSelected, box.Lines.IsKeyboardFocusWithin));

        // A line more, above where the page stands.
        backend.Subscriptions = [.. backend.Subscriptions, Plan("Books", 2)];
        await model.Subscriptions.LoadAsync();
        await Idle(window);
        Assert.Equal((at, 0, true, true), (page.VerticalOffset, focused, Item("work").IsSelected, Item("work").IsKeyboardFocused));
        Assert.Equal(model.ResetRows().Select(r => r.Key), box.Lines.Items.Cast<ResetRow>().Select(r => r.Key));

        // In another order, with the keyboard on a line that others go before and after.
        Item("Music").Focus();
        await Idle(window);
        await Away("Music");
        (at, focused) = (page.VerticalOffset, 0);
        backend.Subscriptions = [Plan("Music", 4) with { Id = backend.Subscriptions.Single(s => s.Name == "Music").Id }, .. backend.Subscriptions.Where(s => s.Name != "Music").Select(s => s with { Next = s.Name == "Books" ? s.Next.AddDays(9) : s.Next.AddDays(-3) })];
        await model.Subscriptions.LoadAsync();
        await Idle(window);
        Assert.Equal((at, 0, true), (page.VerticalOffset, focused, Item("Music").IsKeyboardFocused));
        Assert.Equal(["Films", "Music", "Books"], box.Lines.Items.Cast<ResetRow>().Select(r => r.Name).Where(n => n is "Films" or "Music" or "Books"));

        // Without that line, the one in its place gets the keyboard.
        backend.Subscriptions = [.. backend.Subscriptions.Where(s => s.Name != "Music")];
        await model.Subscriptions.LoadAsync();
        await Idle(window);
        Assert.True(Item("Books").IsKeyboardFocused);
        window.Close();
    });

    [Fact]
    public void The_list_says_the_same_as_the_time_line() => OnWindowThread(async () =>
    {
        var (window, _, box) = await Resets();
        box.As(isList: true, period: 2);
        await Idle(window);
        Assert.Equal((false, true), (box.TimeLine.IsVisible, box.DayList.IsVisible));
        var lines = box.DayItems.Items.Cast<ResetDay>().SelectMany(d => d.Lines).ToList();
        Assert.Equal(box.Lines.Items.Cast<ResetRow>().Sum(r => r.Marks.Count), lines.Count);
        Assert.Equal(lines.OrderBy(l => l.What.Moment).Select(l => l.What), lines.Select(l => l.What));
        window.Close();
    });

    [Theory]
    [InlineData(480, 1)]
    [InlineData(480, 2.25)]
    [InlineData(1400, 2.25)]
    public void Nothing_of_the_time_line_is_cut_off(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var (window, _, box) = await Resets(width: width);
            foreach (var isList in new[] { false, true })
            {
                box.As(isList);
                await Idle(window);
                foreach (var part in Inside<FrameworkElement>(box).Where(p => p.IsVisible && p is TextBlock or ResetSign or Button))
                {
                    var at = part.TransformToAncestor(box).TransformBounds(new(0, 0, part.ActualWidth, part.ActualHeight));
                    Assert.True(at.Left >= -1 && at.Right <= box.ActualWidth + 1, $"{(part as TextBlock)?.Text ?? part.ToolTip}: {at} in {box.ActualWidth}");
                }
            }
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void Resets_are_there_too_while_nothing_is_counted() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Choices = new() { Off = true } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync(asked: true);
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        var page = (TokensPage)window.GoTo(Place.Usage)!;
        await Until(window, () => page.ResetsWhenOff.Child == page.Resets && page.Resets!.IsVisible);
        Assert.Null(page.ResetsPlace.Child);
        window.Close();
    });

    [Fact]
    public void The_calendar_file_goes_where_it_is_said_and_the_answer_stands_beside_the_button() => OnWindowThread(async () =>
    {
        var (window, _, box) = await Resets();
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"omnigraft-test-{Guid.NewGuid():N}.ics");
        try
        {
            box.ChooseFile = () => null;
            box.SaveButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Idle(window);
            Assert.Equal("", box.SaveAnswer.Text);
            box.ChooseFile = () => file;
            box.SaveButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Until(window, () => box.SaveAnswer.Text.StartsWith("Saved with "));
            Assert.StartsWith("BEGIN:VCALENDAR\r\n", System.IO.File.ReadAllText(file));
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(box.SaveAnswer));
        }
        finally { System.IO.File.Delete(file); }
        window.Close();
    });

    [Fact]
    public void Without_a_date_it_says_what_to_do() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend(), () => AppTests.Now);
        await model.LoadAsync();
        var box = new ResetsBox(model);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Visible), (box.Nothing.Visibility, box.Something.Visibility, box.Unknown.Visibility));
    });
}
