using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task Eventually(Func<bool> done)
    {
        for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); }
    }

    [Fact]
    public void A_long_command_is_allowed_only_after_scrolling_through_it() => OnWindowThread(async () =>
    {
        var command = string.Join("\n", Enumerable.Range(1, 200).Select(i => $"echo {i}"));
        var model = AskModel.Of(AskModelTests.Request("Bash", new { command }), () => "work")!;
        var window = new AskWindow(model, 0);
        window.Show();
        var (scroller, allow, deny) = ((ScrollViewer)window.FindName("Scroller"), (Button)window.FindName("AllowButton"), (Button)window.FindName("DenyButton"));
        Assert.False(deny.IsEnabled);
        await Eventually(() => deny.IsEnabled);
        Assert.False(allow.IsEnabled);
        Assert.True(scroller.ScrollableHeight > scroller.ViewportHeight);
        async Task Idle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        // The end was seen, but not what is between.
        scroller.ScrollToEnd();
        await Idle();
        Assert.False(allow.IsEnabled);
        scroller.ScrollToTop();
        await Idle();
        for (var i = 0; !allow.IsEnabled; i++) { Assert.True(i < 200); scroller.PageDown(); await Idle(); }
        Assert.True(scroller.VerticalOffset >= scroller.ScrollableHeight - 1);
        Assert.False(allow.IsDefault);
        window.Close();
        Assert.Equal(HookAnswer.None, await model.Answered);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(2.25)]
    public void Every_kind_of_question_fits_its_window(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            foreach (var (tool, input) in new (string, object)[]
            {
                ("Codex", new { command = new string('x', 400), description = "Do you want to allow this?" }),
                ("Bash", new { command = new string('x', 400), description = "Look" }),
                ("AskUserQuestion", new { questions = new[] { new { question = "Which of these should it be, when the names are long?", multiSelect = true, options = new[] { new { label = new string('y', 150), description = "Long" }, new { label = "B", description = "" } } } } }),
                ("ExitPlanMode", new { plan = "1. Look" }),
                ("mcp__mail__send", new { text = "Hello, see .env" }),
            })
            {
                var model = tool == "Codex" ? AskModel.Of(AskModelTests.Request("Bash", input) with { App = Provider.ChatGpt, HelperId = "h" }, () => "work", new string('t', 150), DateTimeOffset.Now.AddSeconds(30))! : AskModel.Of(AskModelTests.Request(tool, input, "a-helper-with-a-long-name", "mail", "user settings") with { Folder = @"C:\Users\you\Documents\Projects\a-shop-with-a-long-name\.claude\worktrees\another-long-name" }, () => "work")!;
                model.Feedback = tool == "ExitPlanMode" ? "1\n2\n3\n4" : "";
                model.IsOneOfSeveral();
                // The room on a small screen at 150%.
                var window = new AskWindow(model, 2) { MaxHeight = 672 };
                window.Show();
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var root = (FrameworkElement)window.FindName("Root");
                foreach (var part in Inside<FrameworkElement>(root).Where(p => p is ButtonBase { IsVisible: true } or TextBlock { Text.Length: > 0, IsVisible: true }))
                    Assert.InRange(part.TransformToAncestor(root).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, root.ActualWidth + 0.5);
                foreach (var name in new[] { "AllowButton", "BackButton" })
                {
                    var button = (Button)window.FindName(name);
                    Assert.InRange(button.TransformToAncestor(root).TransformBounds(new(0, 0, 1, button.ActualHeight)).Bottom, 1, root.ActualHeight + 0.5);
                }
                Assert.False(window.ShowActivated);
                var scroller = (ScrollViewer)window.FindName("Scroller");
                Assert.InRange(scroller.ViewportHeight * scale, 100, 672);
                foreach (var question in model.Questions) question.Options[0].IsChosen = true;
                model.Feedback = "";
                var allow = (Button)window.FindName("AllowButton");
                for (var i = 0; !allow.IsEnabled; i++) { Assert.True(i < 400, tool); scroller.PageDown(); await Task.Delay(10); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
                window.Close();
            }
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void Answering_here_is_turned_on_only_after_a_yes() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var asked = new List<string>();
        var yes = false;
        var dialog = new AnswersDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, Confirm = text => { asked.Add(text); return yes; } };
        dialog.Show();
        var list = (ItemsControl)dialog.FindName("List");
        var line = (AnswersLine)list.Items[0]!;
        await Eventually(() => line.CanSwitch);
        var box = Inside<CheckBox>(dialog).First();
        // As a screen reader does it, without a click.
        void Press() => ((IToggleProvider)new CheckBoxAutomationPeer(box)).Toggle();
        Press();
        await Eventually(() => asked.Count == 1);
        Assert.False(box.IsChecked);
        Assert.Contains("{ entry }", Assert.Single(asked));
        Assert.Empty(backend.Hooks);
        yes = true;
        Press();
        await Eventually(() => line.IsOn && line.CanSwitch);
        Assert.True(box.IsChecked);
        Assert.Contains("Nothing was asked", line.State);
        Press();
        await Eventually(() => !line.IsOn && line.CanSwitch);
        Assert.Equal(2, asked.Count);
        backend.HookProblem = new GraftException("The file is read-only.");
        Press();
        await Eventually(() => line.CanSwitch && line.State.Contains("read-only"));
        Assert.False(box.IsChecked);
        dialog.Close();
    });

    [Fact]
    public void After_an_answer_to_Codex_the_keyboard_goes_back_and_Esc_closes_the_window() => OnWindowThread(async () =>
    {
        var model = AskModel.Of(AskModelTests.OfCodex("dir"), () => "work")!;
        var brought = new List<nint>();
        var window = new AskWindow(model, 0) { Front = () => 77, Bring = to => { brought.Add(to); return true; } };
        var isClosed = false;
        window.Closed += (_, _) => isClosed = true;
        window.Show();
        var deny = (Button)window.FindName("DenyButton");
        await Eventually(() => deny.IsEnabled);
        var source = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(window)!;
        SendMessage(source.Handle, 0x0021, source.Handle, 0x02010001); // WM_MOUSEACTIVATE
        Assert.Empty(brought);
        deny.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal([77], brought);
        Assert.False(isClosed);
        window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        Assert.True(isClosed);
        Assert.Equal(HookDecision.Deny, (await model.Answered).Do);
    });

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint first, nint second);

    [Fact]
    public void What_came_of_an_answer_to_Codex_is_said_and_then_the_window_goes() => OnWindowThread(async () =>
    {
        var now = AppTests.Now;
        var model = AskModel.Of(AskModelTests.OfCodex("dir"), () => "work", until: now.AddSeconds(20), now: () => now)!;
        var window = new AskWindow(model, 0);
        var isClosed = false;
        window.Closed += (_, _) => isClosed = true;
        window.Show();
        var (allow, back, footer, hint) = ((Button)window.FindName("AllowButton"), (Button)window.FindName("BackButton"), (TextBlock)window.FindName("FooterText"), (TextBlock)window.FindName("HintText"));
        Assert.Equal(("Codex asks for permission", "Answer in Codex"), (window.Title, back.Content));
        Assert.Contains("20 seconds", footer.Text);
        now = now.AddSeconds(5);
        await Eventually(() => footer.Text.Contains("15 seconds"));
        await Eventually(() => allow.IsEnabled);
        Assert.False(window.IsLeaving);
        allow.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal(HookDecision.Allow, (await model.Answered).Do);
        Assert.Equal((true, false, false, false), (window.IsLeaving, allow.IsEnabled, back.IsEnabled, footer.IsVisible));
        model.Tell("");
        Assert.Equal("Sent. If Codex still asks, answer there.", hint.Text);
        Assert.False(isClosed);
        await Eventually(() => isClosed);
    });

    [Fact]
    public void Codex_has_a_part_of_its_own_with_what_keeps_it_from_asking() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { ChatGpts = { ["work"] = "" } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var (asked, yes) = ("", true);
        var dialog = new AnswersDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, Confirm = text => { asked = text; return yes; } };
        dialog.Show();
        var list = (ItemsControl)dialog.FindName("CodexList");
        var line = Assert.Single(list.Items.Cast<AnswersLine>(), l => l.Account.Name == "work" && l.Kind == HookKind.Ask);
        var helpers = Assert.Single(list.Items.Cast<AnswersLine>(), l => l.Account.Name == "work" && l.Kind == HookKind.Hold);
        Assert.All(((ItemsControl)dialog.FindName("List")).Items.Cast<AnswersLine>(), l => Assert.Equal(Provider.Claude, l.Account.Provider));
        await Eventually(() => line.CanSwitch);
        Assert.Equal((HookKind.Ask, "", "Let me answer work of Codex here"), (line.Kind, line.State, line.Spoken));
        line.IsOn = true;
        await Eventually(() => line.IsOn && line.CanSwitch);
        helpers.IsOn = true;
        await Eventually(() => helpers.IsOn && helpers.CanSwitch);
        Assert.Contains("open PreToolUse", helpers.State);
        foreach (var part in new[] { "PreToolUse", HookFile.HoldInCodex, "up to 30 seconds" }) Assert.Contains(part, asked);
        backend.HoldHooks[(Provider.ChatGpt, "work")] = new(HookState.On) { Trust = HookTrust.Trusted };
        await helpers.LookAsync();
        Assert.Contains("until you choose a level", helpers.State);
        asked = dialog.Question(line.Account, HookKind.Ask);
        foreach (var part in new[] { "hooks.json", "{ entry }", "only after you trust it", "Review hooks", "/hooks", HookFile.NameInCodex, "run on this PC" }) Assert.Contains(part, asked);
        Assert.DoesNotContain("Claude", asked);
        Assert.Empty(backend.Hooks);
        async Task<string> Said(HookLook look)
        {
            backend.CodexHooks["work"] = look;
            await line.LookAsync();
            return line.State;
        }
        var on = new HookLook(HookState.On);
        Assert.Contains("skips it until you trust it", await Said(on with { Trust = HookTrust.NeedsReview }));
        Assert.Contains("switched off in Codex", await Said(on with { Trust = HookTrust.SwitchedOff }));
        Assert.Contains("only in sessions with a profile", await Said(on with { Trust = HookTrust.TrustedInProfile }));
        Assert.Contains("can’t tell whether", await Said(on with { Trust = HookTrust.Unknown }));
        Assert.Equal("On. Nothing was asked since OmniGraft started. Codex is set to never ask in this account, so nothing comes unless a session is started with another setting.", await Said(on with { Trust = HookTrust.Trusted, NeverAsks = true }));
        Assert.Contains("A reason.", await Said(on with { Trust = HookTrust.Trusted, Blocked = "A reason." }));
        Assert.Contains("review it again", await Said(new(HookState.Elsewhere)));
        Assert.True(line.CanRepair);
        Assert.Contains("A reason.", await Said(new(HookState.Off) { Blocked = "A reason." }));
        Assert.False(line.CanSwitch);
        await Said(on with { Trust = HookTrust.Trusted });
        line.IsOn = false;
        await Eventually(() => line.State.StartsWith("Off."));
        Assert.Contains("remembers", line.State);
        backend.HookProblem = new IOException("Locked");
        line.IsOn = true;
        await Eventually(() => line.State.Contains("settings of Codex"));
        dialog.Close();
    });

    [Fact]
    public void The_window_sees_that_Codex_trusts_the_entry_when_it_asks() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { ChatGpts = { ["work"] = "" }, CodexHooks = { ["work"] = new(HookState.On) { Trust = HookTrust.NeedsReview } } };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var dialog = new AnswersDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        var line = Assert.Single(((ItemsControl)dialog.FindName("CodexList")).Items.Cast<AnswersLine>(), l => l.Account.Name == "work" && l.Kind == HookKind.Ask);
        await Eventually(() => line.State.Contains("skips it"));
        backend.CodexHooks["work"] = new(HookState.On) { Trust = HookTrust.Trusted };
        var request = AskModelTests.OfCodex("dir") with { Home = HookFile.IdOf(line.Account)! };
        // No terminal shows it.
        backend.Sessions = _ => [new(line.Account, request.Session, AgentState.Working, AppTests.Now)];
        Assert.Equal(HookAnswer.None, await model.Asks.AskAsync(new(request, 0, false), default));
        await Eventually(() => line.State.StartsWith("On. Last asked"));
        dialog.Close();
    });

    [Fact]
    public void A_screen_reader_hears_words_for_each_part_of_a_question() => OnWindowThread(async () =>
    {
        var options = new[] { new { label = "Red" }, new { label = "Blue" } };
        foreach (var request in new[] { AskModelTests.OfCodex("dir"), AskModelTests.Request("AskUserQuestion", new { questions = new[] { new { question = "Which color?", options } } }) })
        {
            var window = new AskWindow(AskModel.Of(request, () => "work", until: AppTests.Now.AddSeconds(20), now: () => AppTests.Now)!, 0);
            window.Show();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var names = Inside<ItemsControl>(window).SelectMany(l => l.Items.Cast<object>()).Select(i => i.ToString()!).ToList();
            Assert.NotEmpty(names);
            Assert.All(names, n => { Assert.DoesNotContain("AskField", n); Assert.DoesNotContain("OmniGraft.App", n); });
            window.Close();
        }
    });

    [Fact]
    public void Several_choices_stay_chosen_in_the_window() => OnWindowThread(async () =>
    {
        var options = new[] { "A", "B", "C" }.Select(label => new { label });
        var model = AskModel.Of(AskModelTests.Request("AskUserQuestion", new { questions = new object[] { new { question = "Several?", multiSelect = true, options }, new { question = "One?", options } } }), () => "work")!;
        var window = new AskWindow(model, 0);
        window.Show();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        foreach (var box in Inside<CheckBox>(window).Where(b => b.IsVisible).Take(2)) ((IToggleProvider)new CheckBoxAutomationPeer(box)).Toggle();
        foreach (var button in Inside<RadioButton>(window).Where(b => b.IsVisible).Take(2)) ((ISelectionItemProvider)new RadioButtonAutomationPeer(button)).Select();
        Assert.Equal(["A, B", "B"], model.Questions.Select(q => q.Answer));
        window.Close();
    });

    [Fact]
    public void A_wide_sketch_keeps_its_lines_and_scrolls_sideways() => OnWindowThread(async () =>
    {
        var wide = string.Join("\n", Enumerable.Repeat("+" + new string('-', 150) + "+", 40));
        var options = new[] { new { label = "Wide", preview = wide }, new { label = "Small", preview = "[ok]" } };
        var window = new AskWindow(AskModel.Of(AskModelTests.Request("AskUserQuestion", new { questions = new[] { new { question = "Which layout?", options } } }), () => "work")!, 0);
        window.Show();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var all = (ScrollViewer)window.FindName("Scroller");
        var sketches = Inside<ScrollViewer>(all).Where(s => s != all && s.Content is TextBlock).ToList();
        Assert.Equal([true, false], sketches.Select(s => s.ScrollableWidth > 0));
        Assert.Equal([true, false], sketches.Select(s => s.Focusable));
        Assert.All(sketches, s => Assert.Equal(TextWrapping.NoWrap, ((TextBlock)s.Content).TextWrapping));
        // What is over a sketch when the wheel turns must not stop the window.
        sketches[0].RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(all.VerticalOffset > 0);
        Assert.Equal(0, sketches[0].HorizontalOffset);
        window.Close();
    });

    [Fact]
    public void A_message_is_written_and_sent_from_the_window() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var home = new Account { Provider = Provider.ChatGpt, Name = "work", DataDir = @"X:\a", HomeDir = @"X:\b" };
        Agent One(string id) => new(home, id, AgentState.Idle, DateTimeOffset.Now) { IsOnScreen = true, Chat = new(home, id, @"X:\b\" + id, id, @"X:\shop", DateTimeOffset.Now) };
        backend.Sessions = _ => [One("a"), One("b")];
        var model = new AgentsModel(backend, () => [home], () => DateTimeOffset.Now, default);
        var window = new PageWindow(new AgentsPage(model)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        async Task Idle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Eventually(() => model.Rows.Count == 2);
        await Idle();
        var (part, box, send, back, said) = ((FrameworkElement)window.FindName("MessagePart"), (TextBox)window.FindName("MessageBoxText"), (Button)window.FindName("SendButton"), (Button)window.FindName("TakeBackButton"), (TextBlock)window.FindName("MessageText"));
        Assert.Equal((true, false, false), (part.IsVisible, send.IsEnabled, back.IsVisible));
        box.Text = "Go on";
        box.CaretIndex = 2;
        await model.LookAsync();
        await Idle();
        Assert.Equal((2, true), (box.CaretIndex, send.IsEnabled));
        send.RaiseEvent(new(ButtonBase.ClickEvent));
        await Eventually(() => back.IsVisible);
        Assert.Equal(("", "Left for Codex."), (box.Text, said.Text));
        // Files go to the session they are dropped on, and next to a session to the chosen one.
        var list = (ListBox)window.FindName("List");
        var last = (DependencyObject)list.ItemContainerGenerator.ContainerFromItem(model.Rows[1]);
        Assert.Same(model.Rows[1], window.PageAs<AgentsPage>().RowAt(Inside<TextBlock>(last).First()));
        Assert.Same(model.Rows[0], window.PageAs<AgentsPage>().RowAt(said));
        Assert.Equal([@"C:\x.txt"], AgentsPage.FilesIn(new DataObject(DataFormats.FileDrop, new[] { @"C:\x.txt" })));
        Assert.Empty(AgentsPage.FilesIn(new DataObject("text")));
        DragEventArgs Drag(RoutedEvent its, UIElement on, DragDropEffects allowed)
        {
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null,
                [new DataObject(DataFormats.FileDrop, new[] { @"C:\x.txt" }), DragDropKeyStates.None, allowed, on, new Point()], null)!;
            args.RoutedEvent = its;
            on.RaiseEvent(args);
            return args;
        }
        var over = Drag(DragDrop.PreviewDragOverEvent, box, DragDropEffects.Copy | DragDropEffects.Move);
        Assert.Equal((true, DragDropEffects.Copy), (over.Handled, over.Effects));
        // A move could make the other program delete the file.
        Assert.Equal(DragDropEffects.None, Drag(DragDrop.PreviewDropEvent, box, DragDropEffects.Move).Effects);
        Assert.Equal("", box.Text);
        Drag(DragDrop.PreviewDropEvent, box, DragDropEffects.Copy);
        await Idle();
        Assert.Equal((@"C:\x.txt ", 9), (box.Text, box.CaretIndex));
        // The session goes while something is typed.
        box.Text = "More";
        backend.Sessions = _ => [One("b")];
        await model.LookAsync();
        await Idle();
        Assert.Equal((true, true, "More"), (part.IsVisible, back.IsVisible, box.Text));
        Assert.Equal("a", ((AgentRow)((ListBox)window.FindName("List")).SelectedItem).Agent.Id);
        // The first one comes back while the next is typed, and the caret stays where it was.
        backend.LookingAt = m => m with { State = MessageState.Failed, Problem = "Limit" };
        window.Activate();
        box.Focus();
        box.CaretIndex = 3;
        var typing = box.IsKeyboardFocused;
        await model.LookAsync();
        await Idle();
        Assert.Equal("Go on\n\nMore", box.Text);
        if (typing) Assert.Equal(box.Text.Length - 1, box.CaretIndex);
        // With nothing of it left, another one is chosen, and the keyboard isn't in the box for that one.
        model.Selected = model.Rows[0];
        await Idle();
        Assert.Equal(("", ""), (box.Text, said.Text));
        box.Focus();
        typing = box.IsKeyboardFocused;
        backend.Sessions = _ => [One("c")];
        await model.LookAsync();
        await Idle();
        Assert.Equal("c", model.Selected!.Agent.Id);
        Assert.False(box.IsKeyboardFocused);
        if (typing) Assert.True(((ListBox)window.FindName("List")).IsKeyboardFocusWithin);
        // The same when the session was closed while another window had the keyboard.
        box.Focus();
        typing = box.IsKeyboardFocused;
        var other = new Window { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        other.Show();
        other.Activate();
        await Idle();
        backend.Sessions = _ => [One("d")];
        await model.LookAsync();
        other.Close();
        window.Activate();
        await Idle();
        Assert.False(box.IsKeyboardFocused);
        if (typing && window.IsActive) Assert.True(((ListBox)window.FindName("List")).IsKeyboardFocusWithin);
        window.Close();
    });

    [Fact]
    public void A_question_takes_no_keyboard_and_goes_on_beside_a_dialog() => OnWindowThread(async () =>
    {
        var text = new TextBox();
        var mine = new Window { Content = text, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        mine.Show();
        SetActiveWindow(new System.Windows.Interop.WindowInteropHelper(mine).Handle);
        text.Focus();
        var before = GetActiveWindow();
        var window = new AskWindow(AskModel.Of(AskModelTests.Request("Bash", new { command = "dir" }), () => "work")!, 0);
        window.Show();
        await Task.Delay(200);
        Assert.Equal(before, GetActiveWindow());
        Assert.False(window.IsKeyboardFocusWithin);
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var dialog = new Window { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        var isEnabled = false;
        dialog.Loaded += async (_, _) => { for (var i = 0; !(isEnabled = IsWindowEnabled(handle)) && i < 200; i++) await Task.Delay(50); dialog.Close(); };
        dialog.ShowDialog();
        Assert.True(isEnabled);
        window.Close();
        mine.Close();
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetActiveWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);

    /// The model is made before the app runs, when the thread has no context yet.
    [Fact]
    public void Questions_come_to_the_thread_of_the_windows()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        var account = new Account { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work\app", HomeDir = @"X:\work\home" };
        var asks = new Asks(new FakeBackend(), () => [account], () => false, () => AppTests.Now, default);
        OnWindowThread(async () =>
        {
            await asks.StartAsync("OmniGraft.Test." + Guid.NewGuid().ToString("N"));
            var here = Environment.CurrentManagedThreadId;
            var threads = new List<int>();
            asks.Changed += () => threads.Add(Environment.CurrentManagedThreadId);
            var asked = Task.Run(() => asks.AskAsync(new(AskModelTests.Request("Bash", new { command = "dir" }, home: HookFile.IdOf(account)!), 7, false), default));
            await Eventually(() => asks.Current is not null);
            asks.Current!.HandBack();
            await asked;
            await Eventually(() => threads.Count == 2);
            Assert.All(threads, t => Assert.Equal(here, t));
        });
    }
}
