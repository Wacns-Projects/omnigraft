using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Fact]
    public void Every_group_of_conversations_is_one_card() => OnWindowThread(async () =>
    {
        var main = new MainModel(new DemoBackend());
        await main.LoadAsync();
        var model = main.Chats();
        var window = Shown(model, 900, 700);
        await Until(window, () => model.Rows.Count == 40);
        foreach (var group in Enum.GetValues<GroupBy>())
        {
            model.Group = group;
            model.Sort([model.Rows[3]], n => n with { Pinned = true });
            var rows = model.Rows.ToList();
            Assert.StartsWith("Pinned", rows[0].Heading);
            Assert.All(rows, r => Assert.Equal(r.Heading.Length > 0, r.IsFirst));
            // A card ends where the next one begins.
            Assert.All(rows.Zip(rows.Skip(1)), p => Assert.Equal(p.First.IsLast, p.Second.IsFirst));
            Assert.True(rows[^1].IsLast);
        }
        // The day stands above, so the row has only the time. A pinned one stands under no day.
        model.Group = GroupBy.Date;
        // Just after midnight the newest made-up one is from yesterday.
        var newest = model.Rows.SkipWhile(r => !r.Heading.StartsWith("Today") && !r.Heading.StartsWith("Yesterday")).First();
        Assert.Equal((newest.Time, true), ($"{(newest.Heading.StartsWith("Today") ? "Today" : "Yesterday")} {newest.When}", model.Rows[0].When == model.Rows[0].Time));
        Assert.Contains(model.Rows, r => r.Warning.StartsWith("Claude Code deletes it in") && !r.Rest.Contains("deletes"));
        window.Close();
    }, "en-US");

    [Fact]
    public void The_bar_shows_what_can_be_done_with_the_chosen_ones() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var main = new MainModel(backend);
        await main.LoadAsync();
        var account = backend.Accounts().First(a => a is { Provider: Provider.Claude }) with { HomeDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "og-none") };
        Chat One(int n) => ChatsModelTests.Made(account, $"00000000-0000-4000-8000-00000000000{n}", $"Trip {n}", n) with { File = System.IO.Path.Combine(account.HomeDir!, "projects", "p", $"00000000-0000-4000-8000-00000000000{n}.jsonl") };
        backend.Conversations[account.Name] = new([One(1), One(2)]);
        var model = main.Chats();
        var window = Shown(model, 900, 700);
        await Until(window, () => model.Rows.Count == 2);
        T Find<T>(string name) => (T)window.FindName(name);
        var (list, chosen, open, restore, more) = (Find<ListBox>("List"), Find<TextBlock>("ChosenText"), Find<Button>("OpenButton"), Find<Button>("RestoreButton"), Find<Button>("MoreButton"));
        Button[] groups = [Find<Button>("SortButton"), Find<Button>("CopyButton"), Find<Button>("DeleteButton")];
        await Settle(window);
        var height = list.ActualHeight;
        // Its picture has no letter, and the key works all the same.
        foreach (var now in new Chat[][] { [One(1)], [One(1), One(2)] })
        {
            backend.Conversations[account.Name] = new(now);
            AccessKeyManager.ProcessKey(PresentationSource.FromVisual(window), "R", false);
            await Until(window, () => model.Rows.Count == now.Length);
        }
        Assert.All(groups, b => Assert.Equal((true, false), (b.IsVisible, b.IsEnabled)));
        list.SelectAll();
        await Settle(window);
        Assert.Equal("2 conversations selected", chosen.Text);
        list.UnselectAll();
        list.SelectedItem = model.Rows[0];
        await Settle(window);
        // Tab goes down the page: the search, the filters, the list and what is done with the chosen one.
        Find<TextBox>("SearchBox").Focus();
        var way = new List<string>();
        for (var i = 0; i < 15; i++)
        {
            var at = (FrameworkElement)FocusManager.GetFocusedElement(window);
            way.Add(at is ListBoxItem ? "Row" : at.Name);
            at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        Assert.Equal(["SearchBox", "GroupBox", "Row", "OpenButton", "DeleteButton"], way.Distinct().Where(n => n is "SearchBox" or "GroupBox" or "Row" or "OpenButton" or "DeleteButton"));
        // The list doesn't move under the mouse.
        Assert.Equal(("Trip 1", height), (chosen.Text, list.ActualHeight));
        Assert.All(groups, b => Assert.True(b.IsEnabled));
        // Every action is in one of the groups, and what can't be undone comes last.
        var page = window.PageAs<ChatsPage>();
        Assert.Equal([ChatAction.Open, ChatAction.Arrange, ChatAction.Save, ChatAction.Delete], page.Actions([model.Rows[0]]).Select(a => a.Group).Distinct());
        // With one thing to delete, the button asks at once. The answer stands beside it, and not above.
        page.Confirm = (_, _) => true;
        groups[2].RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => model.Kept.StartsWith("1 conversation is deleted") && model.Rows.Count == 1 && model.ViewChoices.Any(c => c.Key == ChatsModel.Deleted));
        Assert.Equal((model.Kept, ""), (Find<TextBlock>("KeptText").Text, Find<TextBlock>("KeptAboveText").Text));
        model.View = ChatsModel.Deleted;
        await Until(window, () => model.Rows is [{ Chat.Deleted: not null }]);
        list.SelectedItem = model.Rows[0];
        await Settle(window);
        Assert.Equal((false, true, false, true), (open.IsVisible, restore.IsVisible, groups[0].IsVisible, groups[2].IsVisible));
        // The same in a narrow window, where one button has it all.
        window.Width = 420;
        await Settle(window);
        Assert.Equal((true, true, true, false), (restore.IsVisible, more.IsVisible, more.IsEnabled, groups[2].IsVisible));
        Assert.Equal(["_Restore", "_Delete for good…"], page.SortMenu([model.Rows[0]]).Items.OfType<MenuItem>().Select(i => i.Header));
        window.Width = 900;
        await Settle(window);
        restore.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => model.Kept == "1 conversation is back." && model.ViewChoices.All(c => c.Key != ChatsModel.Deleted));

        // Without room, the groups are in one menu and the filters behind a button.
        model.View = ChatsModel.Current;
        window.Width = 420;
        await Settle(window);
        var (boxes, filter) = (Find<FrameworkElement>("Boxes"), Find<ToggleButton>("FilterButton"));
        filter.IsChecked = false;
        await Settle(window);
        Assert.Equal((true, false, true, false), (more.IsVisible, groups[0].IsVisible, filter.IsVisible, boxes.IsVisible));
        // What is left out is never hidden.
        model.Account = model.AccountChoices[1].Key;
        await Settle(window);
        Assert.True(boxes.IsVisible);
        filter.IsChecked = false;
        await Settle(window);
        Assert.Equal((true, $"Only {model.AccountChoices[1].Value}."), (Find<TextBlock>("FilterText").IsVisible, Find<TextBlock>("FilterText").Text));
        window.Close();
    });

    /// The time that this thread really worked, whatever else the PC does meanwhile.
    private static TimeSpan Worked() => GetThreadTimes(GetCurrentThread(), out _, out _, out var system, out var own) ? new(system + own) : throw new System.ComponentModel.Win32Exception();
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetThreadTimes(nint thread, out long made, out long ended, out long system, out long own);

    [Fact]
    public void Twenty_thousand_conversations_stay_quick() => OnWindowThread(async () =>
    {
        var work = new Account { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work", HomeDir = @"X:\hwork" };
        var chats = Enumerable.Range(0, 20_000).Select(i => ChatsModelTests.Made(work, $"id{i}", $"Chat {i}", i, $@"C:\code\p{i % 50}")).ToList();
        var model = new ChatsModel(new FakeBackend { Conversations = { ["work"] = new(chats) } }, () => [work], () => AppTests.Now, CancellationToken.None) { Group = GroupBy.Date };
        var window = Shown(model, 965, 780);
        var list = (ListBox)window.FindName("List");
        await Until(window, () => model.Rows.Count == 20_000);
        var made = Inside<ListBoxItem>(list).Count();
        Assert.InRange(made, 5, 99);
        var times = new List<string>();
        async Task Timed(string what, Action act)
        {
            var before = Worked();
            act();
            await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var took = Worked() - before;
            times.Add($"{what} {took.TotalMilliseconds:0} ms");
            Assert.True(took < TimeSpan.FromSeconds(5), string.Join(", ", times));
        }
        await Timed("group by project", () => model.Group = GroupBy.Project);
        await Timed("group by date", () => model.Group = GroupBy.Date);
        var scroller = Inside<ScrollViewer>(list).First();
        for (var i = 1; i <= 5; i++) await Timed("scroll", () => scroller.ScrollToVerticalOffset(scroller.ScrollableHeight * i / 5));
        await Timed("choose", () => model.Selected = model.Rows[^1]);
        await Timed("choose all", list.SelectAll);
        Assert.Equal("20,000 conversations selected", ((TextBlock)window.FindName("ChosenText")).Text);
        Assert.InRange(Inside<ListBoxItem>(list).Count(), 5, 99);
        window.Close();
    }, "en-US");

    [Theory]
    [InlineData(1000, 1, 700)]
    [InlineData(360, 1, 500)]
    [InlineData(360, 2.25, 640)]
    public void Without_sessions_the_page_says_so_and_fits(double width, double scale, double height) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new AgentsModel(new FakeBackend { Sessions = _ => [] }, () => [], () => DateTimeOffset.Now, default);
            var window = new PageWindow(new AgentsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = width, Height = height };
            window.Show();
            await Until(window, () => model.EmptyText.Length > 0);
            await Settle(window);
            T Find<T>(string name) => (T)window.FindName(name);
            var root = Find<FrameworkElement>("Root");
            Rect At(FrameworkElement part) => part.TransformToAncestor(root).TransformBounds(new(0, 0, part.ActualWidth, part.ActualHeight));
            var (title, awake, empty, view) = (Find<TextBlock>("TitleText"), Find<ComboBox>("AwakeBox"), Find<TextBlock>("EmptyText"), Find<ScrollViewer>("EmptyPart"));
            Assert.False(Find<FrameworkElement>("Pane").IsVisible);
            title.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(title.ActualWidth >= title.DesiredSize.Width - title.Margin.Left - title.Margin.Right - 0.5, $"{title.ActualWidth}");
            foreach (var part in new FrameworkElement[] { title, awake, empty }) Assert.InRange(At(part).Right, 1, root.ActualWidth + 0.5);
            Assert.False(At(title).IntersectsWith(At(awake)));
            Assert.True(empty.IsVisible && Find<TextBlock>("NoteText").IsVisible);
            Assert.True(view.ActualHeight > 60, $"{view.ActualHeight}");
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Theory]
    [InlineData(1000, true)]
    [InlineData(600, false)]
    public void The_chosen_session_has_its_own_part(double width, bool isBeside) => OnWindowThread(async () =>
    {
        var demo = new DemoBackend();
        var model = new AgentsModel(demo, demo.Accounts, () => DateTimeOffset.Now, default) { WhyNotSay = agents => agents.ToDictionary(a => a.Key, _ => "") };
        var window = new PageWindow(new AgentsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = width, Height = 700 };
        window.Show();
        await Until(window, () => model.Rows.Count == 4);
        await Settle(window);
        T Find<T>(string name) => (T)window.FindName(name);
        var (root, list, pane) = (Find<FrameworkElement>("Root"), Find<ListBox>("List"), Find<FrameworkElement>("Pane"));
        Assert.Equal(["Waiting for you (1)", "Working (2)", "", "Finished (1)"], model.Rows.Select(r => r.Heading));
        Assert.Equal(["Waiting", "Working", "Working", "Idle"], model.Rows.Select(r => r.Tone));
        Assert.Equal(("Waiting for: permission prompt", ""), (model.Rows[0].WaitText, model.Rows[1].WaitText));
        var at = pane.TranslatePoint(default, root);
        Assert.Equal(isBeside, at.X > list.ActualWidth - 1);
        Assert.Equal(isBeside, at.Y < 1);
        Assert.Equal(model.Rows[0].Title, Find<TextBlock>("ChosenText").Text);
        // Its last steps are in one of the two places, never in both.
        Assert.Equal(isBeside, Find<FrameworkElement>("StepsPart").IsVisible);
        Assert.Equal(!isBeside, Inside<ItemsControl>((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0)).Single().IsVisible);
        foreach (var name in new[] { "GoButton", "OpenButton", "StopButton", "MessageBoxText", "NoteText", "AwakeBox" }) Assert.True(Find<FrameworkElement>(name).IsVisible, name);
        // What belongs to the whole page stays when nothing is chosen.
        model.Selected = null;
        await Settle(window);
        Assert.False(pane.IsVisible);
        Assert.True(Find<FrameworkElement>("NoteText").IsVisible && Find<FrameworkElement>("AwakeBox").IsVisible);
        window.Close();
    });
}
