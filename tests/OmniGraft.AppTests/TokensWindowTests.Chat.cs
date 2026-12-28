// The look the app has. Without it, WPF uses other boxes and lists.
#pragma warning disable WPF0001
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The window that shows one conversation.
public sealed partial class TokensWindowTests
{
    private static async Task<ChatWindow> OpenReader(ChatModel model, double width = 760, double height = 700, Action<string>? copy = null)
    {
        var window = new ChatWindow(model, copy) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = width, Height = height };
        window.Show();
        while (!model.IsReady) await Task.Delay(10);
        await SettleReader(window);
        return window;
    }

    private static async Task SettleReader(Window window) { for (var i = 0; i < 10; i++) { await Task.Delay(10); await Settle(window); } }

    private static ListBox Steps(Window window) => (ListBox)window.FindName("List");
    private static ListBoxItem RowOf(Window window, StepRow row) => (ListBoxItem)Steps(window).ItemContainerGenerator.ContainerFromItem(row);
    private static ChatModel DemoReader()
    {
        var backend = new DemoBackend();
        return new(backend, backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[4]);
    }

    private static async Task Press(Window window, Key key)
    {
        var target = Keyboard.FocusedElement as UIElement ?? window;
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        if (!args.Handled) target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        await SettleReader(window);
    }

    [Fact]
    public void A_high_picture_is_as_sharp_as_a_low_one_and_a_small_picture_stays_small() => OnWindowThread(async () =>
    {
        var window = await OpenReader(DemoReader());
        window.ThemeMode = ThemeMode.Dark;
        await SettleReader(window);
        var row = new StepRow(ChatModelTests.Step(0, StepKind.Reply, "Sharp letters HHHHHH"), 0, Provider.Claude, () => "");
        // How often one pixel is far from the next.
        int Edges(int rows)
        {
            var picture = ChatExport.Draw(window, Enumerable.Repeat((row, (System.Windows.Media.Imaging.BitmapSource?)null, 0), rows))!;
            var pixels = new byte[picture.PixelWidth * 4 * picture.PixelHeight];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return Enumerable.Range(1, pixels.Length / 4 - 1).Count(i => Math.Abs(pixels[i * 4] - pixels[i * 4 - 4]) > 100);
        }
        Assert.InRange(Edges(100), Edges(1) * 80, Edges(1) * 120);
        var small = ChatModel.Decode(PngOf(100, 40), 4000, 4000);
        Assert.InRange(ChatExport.Draw(window, [(row, small.Picture, small.Width)])!.PixelHeight, 100, 300);
        window.Close();
    });

    private static byte[] PngOf(int width, int height)
    {
        using var made = new MemoryStream();
        new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, new byte[width * 3 * height], width * 3)) } }.Save(made);
        return made.ToArray();
    }

    [Fact]
    public void Selected_steps_become_a_picture() => OnWindowThread(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("og-picture-").FullName;
        try
        {
            var model = DemoReader();
            var window = await OpenReader(model);
            window.ThemeMode = ThemeMode.Dark;
            await SettleReader(window);
            var (list, status, path) = (Steps(window), (TextBlock)window.FindName("Status"), Path.Combine(folder, "a.png"));
            list.UnselectAll();
            await window.SaveAsync(path);
            Assert.StartsWith("Select the steps", status.Text);
            foreach (var row in model.Rows.Take(3)) list.SelectedItems.Add(row);
            await window.SaveAsync(path);
            Assert.StartsWith("Saved.", status.Text);
            var (picture, width, height) = ChatModel.Decode(File.ReadAllBytes(path), 4000, 20_000);
            Assert.Equal(ChatExport.PictureWidth * 2, width);
            Assert.InRange(height, 200, 4000);
            // Not only the background.
            var pixels = new byte[width * 4 * height];
            new System.Windows.Media.Imaging.FormatConvertedBitmap(picture, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(pixels, width * 4, 0);
            Assert.True(pixels.Where((_, i) => i % 4 == 0).Distinct().Count() > 20);
            // The left margin is kept.
            Assert.Single(Enumerable.Range(0, height).SelectMany(y => Enumerable.Range(0, 40).Select(x => BitConverter.ToInt32(pixels, (y * width + x) * 4))).Distinct());
            window.Close();
        }
        finally { Directory.Delete(folder, true); }
    });

    [Theory]
    [InlineData(360, 1)]
    [InlineData(760, 1)]
    [InlineData(540, 2.25)]
    [InlineData(1400, 2.25)]
    public void The_reader_fits_its_window(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = DemoReader();
            var window = await OpenReader(model, width, 360 * scale);
            var (root, list) = ((FrameworkElement)window.FindName("Root"), Steps(window));
            // The boxes above leave room for the conversation.
            Assert.True(list.ActualHeight > root.ActualHeight * 0.25, $"{list.ActualHeight} of {root.ActualHeight}");
            foreach (var part in Inside<FrameworkElement>(root).Where(e => e is TextBlock or ButtonBase or TextBox && e.IsVisible && e.ActualWidth > 0))
                Assert.InRange(part.TransformToAncestor(root).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 0, root.ActualWidth + 0.5);
            while (!model.CanResume) await Task.Delay(5);
            await SettleReader(window);
            // The bar at the bottom scrolls when there is little room, and the keyboard brings each button into sight.
            foreach (var name in new[] { "ResumeButton", "ResumeCopyButton", "ElsewhereButton", "CommandButton", "CopyButton", "SaveButton" })
            {
                var button = (Button)window.FindName(name);
                button.BringIntoView();
                await SettleReader(window);
                Assert.True(button.IsEnabled);
                Assert.InRange(button.TransformToAncestor(root).TransformBounds(new(0, 0, button.ActualWidth, button.ActualHeight)).Bottom, 1, root.ActualHeight);
            }
            Assert.Contains("Goes on as Claude: Default in", ((TextBlock)window.FindName("ResumeText")).Text);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void A_long_conversation_makes_only_the_rows_on_screen_and_opens_at_a_place() => OnWindowThread(async () =>
    {
        var steps = Enumerable.Range(0, 5000).Select(n => ChatModelTests.Step(n, n % 10 == 0 ? StepKind.Prompt : StepKind.Reply, $"Step {n} " + new string('x', n % 300))).ToList();
        steps[4321] = steps[4321] with { IsCut = true };
        var backend = new FakeBackend { Reading = _ => new(steps, false), Finding = _ => [steps[4321].Place] };
        backend.WholeSteps[steps[4321].Place] = string.Join("\n", Enumerable.Range(0, 3000).Select(n => $"line {n}")) + "\nthe needle";
        var model = new ChatModel(backend, ChatModelTests.Made, "needle", steps[4321].Place);
        var window = await OpenReader(model);
        Assert.InRange(Inside<ListBoxItem>(Steps(window)).Count(), 1, 99);
        var item = RowOf(window, model.Rows[4321]);
        Assert.InRange(item.TranslatePoint(default, Steps(window)).Y, -5, Steps(window).ActualHeight);
        var box = Assert.Single(Inside<TextBox>(item), b => b.IsVisible);
        Assert.Equal("needle", box.SelectedText);
        Assert.InRange(box.GetRectFromCharacterIndex(box.SelectionStart).Top, 0, box.ActualHeight);
        Assert.NotNull(AdornerLayer.GetAdornerLayer(box)!.GetAdorners(box));
        Assert.Equal("1 of 1", ((TextBlock)window.FindName("FoundText")).Text);
        Assert.Equal(model.Prompts[432], ((ComboBox)window.FindName("GoToBox")).SelectedItem);
        // Another prompt from the list above.
        ((ComboBox)window.FindName("GoToBox")).SelectedIndex = 3;
        await SettleReader(window);
        Assert.Equal(30, ((StepRow)Steps(window).SelectedItem).Number);
        Assert.InRange(RowOf(window, model.Rows[30]).TranslatePoint(default, Steps(window)).Y, -5, 40);
        // The rows are listed anew with another kind, and the place stays.
        await model.GoAsync(steps[4000].Place);
        model.ShowsThinking = true;
        await SettleReader(window);
        Assert.Equal(4000, ((StepRow)Steps(window).SelectedItem).Number);
        Assert.InRange(Inside<ListBoxItem>(Steps(window)).Count(), 1, 99);
        window.Close();
    });

    [Fact]
    public void Resuming_answers_beside_its_button() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "a")], false), Careful = "It is open." };
        var model = new ChatModel(backend, ChatModelTests.Made);
        var window = await OpenReader(model);
        var (button, status, yes) = ((Button)window.FindName("ResumeButton"), (TextBlock)window.FindName("Status"), false);
        window.Confirm = _ => yes;
        while (!button.IsEnabled) await Task.Delay(5);
        async Task Click() { button.RaiseEvent(new(ButtonBase.ClickEvent)); await SettleReader(window); }
        await Click();
        Assert.Equal((0, ""), (backend.Resumed.Count, status.Text));
        yes = true;
        await Click();
        await Until(window, () => status.Text.Length > 0);
        Assert.Equal((1, "Opened in a terminal."), (backend.Resumed.Count, status.Text));
        var elsewhere = (Button)window.FindName("ElsewhereButton");
        async Task Choose(string? folder) { window.ChooseFolder = () => folder; elsewhere.RaiseEvent(new(ButtonBase.ClickEvent)); await SettleReader(window); }
        await Choose(null);
        Assert.Single(backend.Resumed);
        await Choose(@"X:\new");
        // The folder is written down last.
        await Until(window, () => backend.ResumedIn.Count == 2);
        Assert.Equal([null, @"X:\new"], backend.ResumedIn);
        await Click();
        await Until(window, () => status.Text == "Opened in a terminal.");
        // Reading it again chooses a step anew, which has nothing to do with the answer.
        await window.ShowAsync("", null);
        await model.ReadAsync();
        await SettleReader(window);
        Steps(window).SelectedIndex = -1;
        Steps(window).SelectedIndex = 0;
        Assert.Equal("Opened in a terminal.", status.Text);
        window.Close();
    });

    [Fact]
    public void Text_of_a_conversation_is_only_text() => OnWindowThread(async () =>
    {
        const string text = "See https://example.com/_a_ and file://server/share, <Hyperlink NavigateUri=\"https://example.com\">x</Hyperlink> {Binding Title} [a](b) _c";
        var kinds = Enum.GetValues<StepKind>().Where(k => k != StepKind.Picture).ToList();
        var model = new ChatModel(new FakeBackend { Reading = _ => new(kinds.Select((k, i) => ChatModelTests.Step(i, k, text, text)).ToList(), false) }, ChatModelTests.Made with { Title = text }) { };
        model.ShowsThinking = true;
        var window = await OpenReader(model, height: 1400);
        foreach (var row in model.Rows) await model.ToggleAsync(row);
        await SettleReader(window);
        Assert.Empty(Inside<TextBlock>(window).SelectMany(b => b.Inlines).OfType<Hyperlink>());
        var boxes = Inside<TextBox>(Steps(window)).Where(b => b.IsVisible).ToList();
        Assert.NotEmpty(boxes);
        Assert.All(boxes, b => Assert.Equal((text, true), (b.Text, b.IsReadOnly)));
        // An underscore isn't taken for an access key.
        Assert.Equal(text, ((TextBlock)window.FindName("TitleText")).Text);
        Assert.Contains(Inside<TextBlock>(Steps(window)), b => b.Text == "Command: " + text);
        Assert.Contains(Inside<TextBlock>((ComboBox)window.FindName("GoToBox")), b => b.Text.Contains("https://example.com/_a_"));
        window.Close();
    });

    [Fact]
    public void The_keyboard_opens_a_step_and_goes_through_a_high_one() => OnWindowThread(async () =>
    {
        var copied = "";
        var steps = new List<ChatStep>
        {
            ChatModelTests.Step(0, StepKind.Prompt, string.Join("\n", Enumerable.Range(0, 60))), ChatModelTests.Step(1, StepKind.Command, "run", "Bash", "a"),
            ChatModelTests.Step(2, StepKind.Result, string.Join("\n", Enumerable.Range(0, 60)), "", "a"), ChatModelTests.Step(3, StepKind.Reply, "Done."),
        };
        var model = new ChatModel(new FakeBackend { Reading = _ => new(steps, false) }, ChatModelTests.Made);
        var window = await OpenReader(model, height: 500, copy: text => copied = text);
        var list = Steps(window);
        Assert.Equal(0, list.SelectedIndex);
        var item = RowOf(window, model.Rows[0]);
        Assert.StartsWith("You, ", AutomationProperties.GetName(item));
        Assert.Equal(AutomationHeadingLevel.Level2, AutomationProperties.GetHeadingLevel(item));
        var scroller = Inside<ScrollViewer>(list).First();
        var top = scroller.VerticalOffset;
        Assert.True(window.ScrollWithin(item, Key.Down));
        await SettleReader(window);
        Assert.InRange(scroller.VerticalOffset, top + 40, top + 60);
        var presses = 0;
        while (window.ScrollWithin(item, Key.PageDown) && ++presses < 20) await SettleReader(window);
        Assert.InRange(presses, 1, 10);
        Assert.False(window.ScrollWithin(item, Key.Down));

        ((Button)window.FindName("CopyButton")).RaiseEvent(new(ButtonBase.ClickEvent));
        await SettleReader(window);
        Assert.StartsWith("You, ", copied);
        Assert.EndsWith("59", copied);
        Assert.Equal("Copied.", ((TextBlock)window.FindName("Status")).Text);

        // Only a window in front has the keyboard, which a test can't be sure of.
        await model.GoAsync(steps[1].Place);
        await SettleReader(window);
        if (RowOf(window, model.Rows[1]).Focus() && window.IsActive)
        {
            await Press(window, Key.Enter);
            Assert.True(model.Rows[1].IsOpen);
            Assert.Equal("Result", AutomationProperties.GetName((DependencyObject)Keyboard.FocusedElement));
            await Press(window, Key.Escape);
            Assert.Same(RowOf(window, model.Rows[1]), Keyboard.FocusedElement);
            await Press(window, Key.Enter);
            Assert.False(model.Rows[1].IsOpen);
            ((TextBox)window.FindName("FindBox")).Focus();
            await Press(window, Key.Escape);
            Assert.True(window.IsVisible);
            await Press(window, Key.Escape);
            Assert.False(window.IsVisible);
        }
        window.Close();
    });

    /// What the file says about dots per inch is often wrong, and would make a picture tiny or huge.
    [Theory]
    [InlineData(300)]
    [InlineData(96)]
    [InlineData(10)]
    public void A_picture_is_as_wide_as_its_pixels(double dots) => OnWindowThread(async () =>
    {
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(600, 200, dots, dots, System.Windows.Media.PixelFormats.Bgr32, null, new byte[600 * 4 * 200], 600 * 4)));
        using var file = new System.IO.MemoryStream();
        encoder.Save(file);
        var model = new ChatModel(new FakeBackend { Reading = _ => new([ChatModelTests.Step(0, StepKind.Picture, "", "a.png")], false), ChatPicture = file.ToArray() }, ChatModelTests.Made);
        var window = new ChatWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false, Width = 1000, Height = 700 };
        window.Show();
        for (var i = 0; i < 500 && (model.Rows.Count == 0 || model.Rows[0].Picture is null); i++) await Task.Delay(20);
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var picture = Inside<Image>(window).Single(i => i.Name == "PictureBox");
        Assert.Equal((600, 200), (Math.Round(picture.ActualWidth), Math.Round(picture.ActualHeight)));
        window.Close();
    });

    [Fact]
    public void Only_pictures_on_screen_are_loaded() => OnWindowThread(async () =>
    {
        var steps = Enumerable.Range(0, 200).Select(n => ChatModelTests.Step(n, StepKind.Picture, "", $"{n}.png")).ToList();
        var model = new ChatModel(new FakeBackend { Reading = _ => new(steps, false), ChatPicture = new DemoBackend().ReadPicture(ChatModelTests.Made, default) }, ChatModelTests.Made);
        var window = await OpenReader(model);
        var scroller = Inside<ScrollViewer>(Steps(window)).First();
        int Loaded() => model.Rows.Count(r => r.Picture is not null);
        // Each makes its row higher, so fewer fit by then.
        bool AllSeen() => Inside<ListBoxItem>(Steps(window)).Where(i => i.IsVisible && i.TranslatePoint(new(0, i.ActualHeight), scroller).Y > 0 && i.TranslatePoint(default, scroller).Y < scroller.ViewportHeight)
            .Select(i => (StepRow)i.DataContext).ToList() is { Count: > 0 } seen && seen.All(r => r.Picture is not null);
        await Until(window, AllSeen);
        // Time enough to load others too.
        await SettleReader(window);
        Assert.InRange(Loaded(), 1, 15);
        await model.GoAsync(steps[150].Place);
        await Until(window, () => model.Rows[150].Picture is not null && AllSeen());
        await SettleReader(window);
        Assert.NotNull(model.Rows[150].Picture);
        Assert.Null(model.Rows[75].Picture);
        Assert.InRange(Loaded(), 2, ChatModel.MostPictures);
        window.Close();
    });

    [Fact]
    public void What_is_on_screen_stays_there_when_kinds_change_or_it_is_read_again() => OnWindowThread(async () =>
    {
        var steps = Enumerable.Range(0, 400).Select(n => ChatModelTests.Step(n, n % 10 == 0 ? StepKind.Prompt : n % 10 == 5 ? StepKind.Thinking : StepKind.Reply, $"Step {n}")).ToList();
        var model = new ChatModel(new FakeBackend { Reading = _ => new([.. steps], false) }, ChatModelTests.Made);
        var window = await OpenReader(model);
        var scroller = Inside<ScrollViewer>(Steps(window)).First();
        int Top() => Inside<ListBoxItem>(Steps(window)).Where(i => i.IsVisible && i.TranslatePoint(new(0, i.ActualHeight), scroller).Y > 1 && i.TranslatePoint(default, scroller).Y < scroller.ViewportHeight).Min(i => ((StepRow)i.DataContext).Number);
        // With the wheel, which chooses no step.
        scroller.ScrollToVerticalOffset(6000);
        await SettleReader(window);
        var top = Top();
        Assert.InRange(top, 50, 300);
        model.ShowsThinking = true;
        await SettleReader(window);
        Assert.InRange(Top(), top - 1, top + 1);
        scroller.ScrollToVerticalOffset(12_000);
        await SettleReader(window);
        top = Top();
        steps.Add(ChatModelTests.Step(400, StepKind.Reply, "New"));
        await model.ReadAsync();
        await SettleReader(window);
        Assert.InRange(Top(), top - 1, top + 1);
        window.Close();
    });

    [Fact]
    public void The_list_of_prompts_makes_few_rows_and_goes_to_the_same_one_again() => OnWindowThread(async () =>
    {
        var steps = Enumerable.Range(0, 3000).Select(n => ChatModelTests.Step(n, StepKind.Prompt, $"Step {n}")).ToList();
        var model = new ChatModel(new FakeBackend { Reading = _ => new(steps, false) }, ChatModelTests.Made);
        var window = await OpenReader(model);
        window.ThemeMode = ThemeMode.Dark;
        await SettleReader(window);
        var (box, scroller) = ((ComboBox)window.FindName("GoToBox"), Inside<ScrollViewer>(Steps(window)).First());
        async Task ScrollAwayAndOpen()
        {
            await Until(window, () => scroller.ScrollableHeight > 10_000);
            scroller.ScrollToVerticalOffset(9000);
            await Until(window, () => scroller.VerticalOffset >= 5000 && scroller.VerticalOffset <= 10_000);
            box.IsDropDownOpen = true;
            await Until(window, () => box.ItemContainerGenerator.ContainerFromIndex(0) is not null);
        }
        await ScrollAwayAndOpen();
        Assert.InRange(Enumerable.Range(0, box.Items.Count).Count(i => box.ItemContainerGenerator.ContainerFromIndex(i) is not null), 1, 99);
        var first = (ComboBoxItem)box.ItemContainerGenerator.ContainerFromIndex(0);
        first.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
        await Until(window, () => scroller.VerticalOffset <= 20);
        // And with the keyboard.
        await ScrollAwayAndOpen();
        first = (ComboBoxItem)box.ItemContainerGenerator.ContainerFromIndex(0);
        first.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        await Until(window, () => scroller.VerticalOffset <= 20);
        window.Close();
    });

    [Theory]
    [InlineData(1, 560, 600)]
    [InlineData(2.25, 360, 640)] // as on a small screen
    public void Open_sessions_show_their_state_and_last_steps(double scale, double width, double height) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var model = new AgentsModel(new DemoBackend(), () => new DemoBackend().Accounts(), () => DateTimeOffset.Now, default) { Awake = new(new DemoBackend(), () => [], () => DateTimeOffset.Now, _ => { }, default) };
            var opened = new List<Chat>();
            var window = new PageWindow(new AgentsPage(model) { OpenChat = (c, _, _) => opened.Add(c) }) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Width = width, Height = height };
            window.Show();
            await Until(window, () => model.Rows.Count == 4);
            await Settle(window);
            var list = (ListBox)window.FindName("List");
            Assert.True(list.ActualHeight > 60);
            // The chosen one shows all its last steps, and the others the newest.
            model.Selected = model.Rows[1];
            list.ScrollIntoView(model.Rows[1]);
            await Settle(window);
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(model.Rows[1]);
            Assert.Equal(5, Inside<ItemsControl>(row).Single().Items.Count);
            Assert.True(Inside<ItemsControl>(row).Single().IsVisible);
            model.Selected = model.Rows[0];
            await Settle(window);
            Assert.False(Inside<ItemsControl>(row).Single().IsVisible);
            ((Button)window.FindName("OpenButton")).RaiseEvent(new(ButtonBase.ClickEvent));
            await Until(window, () => opened.Count > 0);
            Assert.Equal(model.Rows[0].Agent.Chat, Assert.Single(opened));
            var box = (ComboBox)window.FindName("AwakeBox");
            Assert.Equal("No", ((ComboBoxItem)box.SelectedItem).Content);
            box.SelectedIndex = 3;
            Assert.Equal(2, model.Awake!.Choice);
            await Settle(window);
            Assert.StartsWith("The PC stays awake until", ((TextBlock)window.FindName("AwakeText")).Text);
            Assert.True(list.ActualHeight > 60);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    }, "en-US");

    /// The window isn't in front in a test, so this looks at which element its focus is on.
    [Fact]
    public void A_session_that_moves_keeps_the_keyboard() => OnWindowThread(async () =>
    {
        var home = new Account { Provider = Provider.Claude, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" };
        Agent One(string id, AgentState state) => new(home, id, state, null);
        var backend = new FakeBackend { Sessions = _ => [One("a", AgentState.Working), One("b", AgentState.Idle)] };
        var model = new AgentsModel(backend, () => [home], () => DateTimeOffset.Now, default);
        var window = new PageWindow(new AgentsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        await Until(window, () => model.Rows.Count == 2);
        await Settle(window);
        var list = (ListBox)window.FindName("List");
        model.Selected = model.Rows[1];
        await Settle(window);
        if (!((ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(model.Rows[1])).Focus() || !list.IsKeyboardFocusWithin) { window.Close(); return; }
        backend.Sessions = _ => [One("b", AgentState.Waiting), One("a", AgentState.Working)];
        await model.LookAsync();
        Assert.Equal("b", ((AgentRow)((ListBoxItem)Keyboard.FocusedElement).Content).Agent.Id);
        window.Close();
    });

    [Theory]
    [InlineData(1, 560)]
    [InlineData(2.25, 360)]
    public void Helper_agents_open_from_their_step_and_from_the_list(double scale, double width) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var backend = new DemoBackend();
            var chat = backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats[0];
            var model = new ChatModel(backend, chat);
            var opened = new List<Chat>();
            var window = new ChatWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, OpenChat = (c, _, _) => opened.Add(c) };
            window.Show();
            await Until(window, () => model.HelpersText.Length > 0);
            await SettleReader(window);

            var one = model.Rows.Single(r => r.Helpers.Count == 1);
            await model.GoAsync(one.Step.Place);
            await SettleReader(window);
            var button = Inside<Button>(RowOf(window, one)).Single(b => b.Content is "Open helper agent");
            Assert.True(button.IsVisible);
            button.RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal("h1", Assert.Single(opened).Helper!.Call);

            var many = model.Rows.Single(r => r.Helpers.Count == 3);
            await model.GoAsync(many.Step.Place);
            await SettleReader(window);
            Inside<Button>(RowOf(window, many)).Single(b => b.Content is "Helper agents (3)…").RaiseEvent(new(ButtonBase.ClickEvent));
            var list = Assert.Single(window.OwnedWindows.OfType<HelpersWindow>());
            list.Width = width;
            var helpers = (HelpersModel)list.DataContext;
            await Until(list, () => helpers.Status.Contains("in all"));
            Assert.Equal(3, helpers.Rows.Count);
            ((Button)list.FindName("AllButton")).RaiseEvent(new(ButtonBase.ClickEvent));
            await Settle(list);
            Assert.Equal(5, helpers.Rows.Count);
            Assert.False(((Button)list.FindName("AllButton")).IsVisible);
            Assert.True(((ListBox)list.FindName("List")).ActualHeight > 60);
            helpers.Selected = helpers.Rows[1];
            ((Button)list.FindName("OpenButton")).RaiseEvent(new(ButtonBase.ClickEvent));
            Assert.Equal("h2", opened[^1].Helper!.Call);
            window.Close();
            Assert.False(list.IsVisible);
        }
        finally { TextSize.Scale = before; }
    }, "en-US");

    [Fact]
    public void A_search_goes_on_in_the_helper_agents() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var model = new ChatsModel(backend, backend.Accounts, () => DateTimeOffset.Now, default);
        var opened = new List<(Chat Chat, string Words, StepPlace? Place)>();
        var window = new PageWindow(new ChatsPage(model) { OpenChat = (c, words, place) => opened.Add((c, words, place)) }) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        await Until(window, () => model.Rows.Count > 0);
        var button = (Button)window.FindName("HelpersButton");
        Assert.False(button.IsVisible);
        model.Search = "discount";
        await Until(window, () => button.IsVisible);
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => model.Rows.Any(r => r.Helpers.Count > 0) && !model.IsSearching);
        Assert.False(button.IsVisible);
        var row = model.Rows.First(r => r.Helpers.Count > 0);
        var list = (ListBox)window.FindName("List");
        list.ScrollIntoView(row);
        list.UpdateLayout();
        Inside<Button>((ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(row)).Single(b => b.Content is "Also in 5 helper agents…").RaiseEvent(new(ButtonBase.ClickEvent));
        var helpers = Assert.Single(window.OwnedWindows.OfType<HelpersWindow>());
        await Until(helpers, () => ((HelpersModel)helpers.DataContext).Status.Contains("in all"));
        ((Button)helpers.FindName("OpenButton")).RaiseEvent(new(ButtonBase.ClickEvent));
        var (chat, words, place) = Assert.Single(opened);
        Assert.Equal(("discount", chat.File), (words, place!.Value.File));
        Assert.NotNull(chat.Helper);
        window.Close();
    });

    [Fact]
    public void Other_conversations_and_earlier_versions_open() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend();
        var chats = backend.LoadChats(backend.Accounts().First(a => a is { Provider: Provider.Claude, IsDefault: true }), default).Chats;
        var model = new ChatModel(backend, chats[1]);
        var opened = new List<Chat>();
        var window = new ChatWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, OpenChat = (c, _, _) => opened.Add(c) };
        window.Show();
        await Until(window, () => model.OthersText.Length > 0);
        await SettleReader(window);
        var others = Inside<Button>((ItemsControl)window.FindName("OthersList")).ToList();
        Assert.Equal(2, others.Count);
        others[1].RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal(chats[3].Id, Assert.Single(opened).Id);

        var again = model.Rows.Single(r => r.Earlier is not null);
        await model.GoAsync(again.Step.Place);
        await SettleReader(window);
        Inside<Button>(RowOf(window, again)).Single(b => b.Content is "Earlier version").RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => model.Selected == again.Earlier);

        var box = (ComboBox)window.FindName("VersionBox");
        Assert.True(box.IsVisible);
        Assert.Equal((3, 0), (box.Items.Count, box.SelectedIndex));
        box.SelectedIndex = 1;
        await SettleReader(window);
        Assert.Equal(1, box.SelectedIndex);
        Assert.DoesNotContain(again.Earlier, model.Rows);
        for (var i = 0; i < 5; i++)
        {
            await model.ReadAsync();
            await SettleReader(window);
            // The choice on screen is still the one that holds.
            Assert.Equal((1, model.Versions[1]), (box.SelectedIndex, model.Version));
        }
        window.Close();
    });

    [Fact]
    public void A_link_the_id_and_the_path_can_be_copied() => OnWindowThread(async () =>
    {
        var copied = "";
        var model = DemoReader();
        var window = await OpenReader(model, copy: text => copied = text);
        var menu = ((Button)window.FindName("MoreButton")).ContextMenu;
        async Task<string> Choose(string header)
        {
            copied = "";
            menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == header).RaiseEvent(new(MenuItem.ClickEvent));
            await Until(window, () => copied.Length > 0);
            return copied;
        }
        Assert.Equal(model.Chat.Id, await Choose("_ID"));
        Assert.Equal(model.Chat.File, await Choose("_File path"));
        Assert.Equal(new(Provider.Claude, model.Chat.Id), ChatLink.Parse(await Choose("_Link to this conversation")));
        model.Selected = model.Rows[2];
        Assert.Equal(model.Rows[2].Step.Place, ChatLink.Parse(await Choose("Link to the selected _step"))!.PlaceIn(model.Chat));
        window.Close();
    });

    [Fact]
    public void The_step_with_the_keyboard_can_be_seen_in_the_dark() => OnWindowThread(async () =>
    {
        var window = await OpenReader(DemoReader());
        window.ThemeMode = ThemeMode.Dark;
        await SettleReader(window);
        var item = Inside<ListBoxItem>(Steps(window)).First();
        // Windows draws its own in black.
        Assert.Null(item.FocusVisualStyle);
        item.Focus();
        await SettleReader(window);
        if (item.IsKeyboardFocused) Assert.Same(window.FindResource("TextFillColorPrimaryBrush"), Inside<Border>(item).First().BorderBrush);
        window.Close();
    });

    [Fact]
    public void Copying_a_damaged_record_says_so() => OnWindowThread(async () =>
    {
        Exception? problem = null;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.UnhandledException += (_, e) => (problem, e.Handled) = (e.Exception, true);
        var model = DemoReader();
        var window = await OpenReader(model, copy: _ => throw new System.IO.InvalidDataException("damaged"));
        ((Button)window.FindName("CopyButton")).RaiseEvent(new(ButtonBase.ClickEvent));
        await SettleReader(window);
        Assert.Null(problem);
        Assert.StartsWith("The text couldn’t be copied.", ((TextBlock)window.FindName("Status")).Text);
        window.Close();
    });
}
