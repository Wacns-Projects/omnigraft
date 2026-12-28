using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Which message is the newest, what is copied of it, and that everything is heard once.
public sealed partial class TokensWindowTests
{
    [ThreadStatic] private static TimeSpan messagesLater;

    /// Everything that is read out meanwhile.
    internal static async Task<List<UIElement>> Heard(Func<Task> work)
    {
        var told = new List<UIElement>();
        void Note(UIElement text) => told.Add(text);
        MainWindow.Announced += Note;
        try { await work(); }
        finally { MainWindow.Announced -= Note; }
        return told;
    }

    internal static async Task<string> Newest(Window window)
    {
        // As after a new message, so that the key doesn't go on from the last one.
        messagesLater += TimeSpan.FromMinutes(2);
        messagesCopied = [];
        await PressCopy(window);
        return messagesCopied.Single();
    }

    [Fact]
    public void A_program_that_is_damaged_is_told_in_a_sentence_without_a_gap()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("omnigraft-test-").FullName, "tool.exe");
        File.WriteAllBytes(file, []);
        var damaged = Assert.Throws<Win32Exception>(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file)));
        const string said = "The file is damaged or isn’t a program for this PC.";
        Assert.Equal("It didn’t start. Windows said: " + said, Problem.Describe(damaged, "It didn’t start."));
        Assert.Equal("tool.exe didn't start: " + said, Assert.Throws<GraftException>(() => Launcher.Start(new(file))).Message);
        Assert.Equal(said, Files.Reason(new Win32Exception(216)));
        Directory.Delete(Path.GetDirectoryName(file)!, true);
        for (var code = 0; code < 16_000; code++) Assert.DoesNotMatch(@"%\d", Files.Reason(new Win32Exception(code)));
        Assert.Equal(new Win32Exception(5).Message, Files.Reason(new Win32Exception(5)));
    }

    [Fact]
    public void What_is_copied_leaves_out_the_folder_of_the_person_and_the_screen_does_not() => OnWindowThread(async () =>
    {
        messagesCopied = [];
        var (before, told) = (Messages.Profile, new List<string>());
        void Hear(string text) => told.Add(text);
        Messages.Profile = @"X:\Users\Made Up";
        MainWindow.Told += Hear;
        try
        {
            var (model, window) = await OpenFrame();
            const string whole = @"Not saved. The process cannot access the file 'X:\Users\Made Up\a.txt'.", copied = @"Not saved. The process cannot access the file '%USERPROFILE%\a.txt'.";
            model.Say(whole, true);
            await Idle(window);
            await PressCopy(window);
            ((MenuItem)Messages.MenuFor(window.MessageText).Items[0]).RaiseEvent(new(MenuItem.ClickEvent));
            Assert.Equal([copied, copied], messagesCopied);
            Assert.Equal(whole, window.MessageText.Text);
            Assert.Equal(["Copied: " + copied, "Copied: " + copied], told);
            window.Close();
        }
        finally { Messages.Profile = before; MainWindow.Told -= Hear; }
    });

    [Fact]
    public void A_new_error_in_a_row_is_newer_than_the_answer_before_it_and_is_not_read_out() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new FakeBackend());
        model.SayUpdate("This is the newest version.");
        await Idle(window);
        Assert.Equal("This is the newest version.", await Newest(window));
        // While that still stands there.
        var row = model.Rows.First();
        var told = await Heard(async () =>
        {
            (row.UsageFailed, row.UsageNote) = (true, "The sign-in has run out.");
            await Idle(window);
        });
        Assert.Empty(told);
        // At once, though the key would go on from the message it copied a moment ago.
        messagesCopied = [];
        await PressCopy(window);
        Assert.Equal(["The sign-in has run out."], messagesCopied);
        // An answer after it is newer again, until it says something else.
        model.SayUpdate("The update couldn’t be installed.", true);
        await Idle(window);
        Assert.Equal("The update couldn’t be installed.", await Newest(window));
        model.SayUpdate("");
        await Idle(window);
        Assert.Equal("The sign-in has run out.", await Newest(window));
        window.Close();
    });

    [Fact]
    public void An_answer_that_was_replaced_does_not_go_before_what_was_there_already() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { UsageProblem = new GraftException("The sign-in has run out.") };
        var (model, window) = await OpenFrame(backend);
        model.SayUpdate("This is the newest version.");
        await Idle(window);
        Assert.Equal("This is the newest version.", await Newest(window));
        model.SayUpdate("");
        await Idle(window);
        Assert.Contains(await Newest(window), model.AllRows.Select(r => r.ShownNote));
        window.Close();
    });

    [Fact]
    public void Only_a_change_is_news_and_not_a_line_about_something_else_or_the_same_words_again() => OnWindowThread(async () =>
    {
        TextBlock Marked(string about)
        {
            var text = new TextBlock { DataContext = about };
            text.SetBinding(TextBlock.TextProperty, new Binding(".") { Mode = BindingMode.OneWay });
            Messages.SetIsMessage(text, true);
            return text;
        }
        var (first, second, third) = (Marked("one"), Marked("two"), new TextBlock { Text = "three" });
        Messages.SetIsMessage(third, true);
        var window = new Window { Content = new StackPanel { Children = { first, second, third } }, Left = -20_000, Top = 0, Width = 300, Height = 200, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Idle(window);
        // What the window opened with isn't new, so it goes from the top.
        Assert.Equal("one", await Newest(window));
        // The line shows another conversation, as when its list is scrolled.
        second.DataContext = "another";
        third.DataContext = "something else, with the same words";
        await Idle(window);
        Assert.Equal("one", await Newest(window));
        third.Text = "Changed.";
        await Idle(window);
        Assert.Equal("Changed.", await Newest(window));
        MainWindow.Announce(first);
        Assert.Equal("one", await Newest(window));
        // A look by itself, which ends as the last one did.
        async Task LookAgain(TimeSpan takes)
        {
            third.Text = "Reading…";
            await Idle(window);
            messagesLater += takes;
            third.Text = "Changed.";
            await Idle(window);
        }
        await LookAgain(TimeSpan.FromSeconds(20));
        Assert.Equal("one", await Newest(window));
        // Something else stood there for long, so it has happened again.
        await LookAgain(TimeSpan.FromMinutes(10));
        Assert.Equal("Changed.", await Newest(window));
        window.Close();
    });

    [Fact]
    public void Why_the_space_was_not_measured_can_be_copied_and_is_the_newest_message() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Measuring = (_, _, _) => throw new IOException("The drive is gone.") };
        var spoken = new List<string>();
        void Hear(string text) => spoken.Add(text);
        MainWindow.Told += Hear;
        try
        {
            var (window, page, model) = await SettingsOf(backend, p => p.Help);
            backend.ShowProblem = new GraftException("There is no browser.");
            var told = await Heard(async () =>
            {
                page.Choose(page.Storage);
                await Until(window, () => model.Storage.Status.Contains("The drive is gone."));
                await Idle(window);
            });
            // Heard once, as a notification.
            Assert.Empty(told);
            Assert.Equal([model.Storage.Status], spoken);
            var text = page.StoragePart.StatusText!;
            Assert.Equal(model.Storage.Status, text.Text);
            Assert.True(RightClick(text));
            Assert.Equal(model.Storage.Status, await Newest(window));
            // Also after another one.
            var other = Inside<TextBlock>(page.StoragePart).First(t => t.IsVisible && t != text && t.Text.Length > 0);
            Messages.SetIsMessage(other, true);
            MainWindow.Announce(other);
            Assert.Equal(other.Text, await Newest(window));
            await model.Storage.MeasureOrStopAsync();
            await Idle(window);
            Assert.Equal(model.Storage.Status, await Newest(window));
            Assert.Equal(model.Storage.Status, AutomationProperties.GetHelpText(page.StoragePart.MeasureButton));
            window.Close();
        }
        finally { MainWindow.Told -= Hear; }
    });

    [Theory]
    [InlineData(true, false, "page")]
    [InlineData(true, true, "panel")]
    [InlineData(false, true, "panel")]
    [InlineData(false, false, "notification")]
    [InlineData(null, false, "notification")]
    public void The_answer_of_a_refresh_is_heard_once(bool? showsAccounts, bool panelIsOpen, string from) => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new FakeBackend());
        var notes = new List<string>();
        Session.TellOfRefresh(model, window, notes.Add);
        var panel = new TrayPanel(model, () => { }) { Left = -20_000, Top = 0 };
        if (showsAccounts == false) window.GoTo(Place.Settings);
        if (showsAccounts is null) window.WindowState = WindowState.Minimized;
        if (panelIsOpen) panel.Show();
        await Idle(window);
        var told = await Heard(async () => { await model.RefreshAsync(asked: true); await Idle(window); });
        Assert.NotEqual("", model.RefreshState);
        var page = Inside<TextBlock>(window).Single(t => t.Name == "RefreshText");
        IEnumerable<string> heard = [.. told.Select(t => t == page ? "page" : t == panel.RefreshText ? "panel" : "?"), .. notes.Select(_ => "notification")];
        Assert.Equal([from], heard);
        // It stays the newest message on the page, wherever it was heard.
        if (showsAccounts == true) Assert.Equal(model.RefreshState, await Newest(window));
        panel.Hide();
        panel.Close();
        window.Close();
    });

    [Fact]
    public void A_message_of_a_window_that_is_not_on_screen_is_left_to_the_notification_and_can_be_copied_later() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(new FakeBackend());
        foreach (var hide in new Action[] { () => window.WindowState = WindowState.Minimized, window.Hide })
        {
            hide();
            Assert.Empty(await Heard(async () => { model.Say("The folder is gone.", true); await Idle(window); }));
            window.WindowState = WindowState.Normal;
            window.Show();
            await Idle(window);
            Assert.Equal("The folder is gone.", await Newest(window));
        }
        Assert.Equal([window.MessageText], await Heard(async () => { model.Say("It is back."); await Idle(window); }));
        window.Close();
    });

    [Theory]
    [InlineData(2)]
    [InlineData(Awake.WhileWorking)]
    public void That_Windows_does_not_keep_the_PC_awake_is_heard_once(int choice) => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { AwakeProblem = new GraftException("Windows didn’t allow it.") };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        backend.Sessions = _ => [new(backend.Accounts().First(a => a.Name == "work"), "a", AgentState.Working, null) { Folder = @"C:\work\shop", Written = AppTests.Now }];
        var window = new PageWindow(new AgentsPage(model.Agents())) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Idle(window);
        var text = (TextBlock)window.FindName("AwakeText");
        var told = await Heard(async () =>
        {
            model.Awake.Choice = choice;
            await Until(window, () => model.Awake.Status == "Windows didn’t allow it.");
            await Idle(window);
            await Idle(window);
        });
        Assert.Single(told, text);
        window.Close();
    });

    [Fact]
    public void A_fault_and_the_address_of_its_page_can_be_copied_whole() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Faults = [new("Errors in a model", "major", AppTests.Now.AddMinutes(-5), false)] };
        var (model, window) = await OpenFrame(backend);
        model.SayUpdate("This is the newest version.");
        await model.Faults.LookAsync();
        await Idle(window);
        var group = model.Groups.First(g => g.Fault.Length > 0);
        var text = Inside<TextBlock>(window).Single(t => t.Name == "FaultText" && t.IsVisible);
        Assert.True(RightClick(text));
        // Also on the link in it.
        Assert.True(RightClick(text, text.Inlines.OfType<System.Windows.Documents.Hyperlink>().Single().Inlines.FirstInline));
        var copied = await Newest(window);
        Assert.StartsWith(group.Fault, copied);
        Assert.Equal(group.Fault + " " + group.FaultPage, copied);
        model.SayUpdate("This is the newest version.");
        Assert.Equal("This is the newest version.", await Newest(window));
        group.Fault = "The page couldn’t be opened. It is at https://status.example.org";
        await Idle(window);
        Assert.StartsWith(group.Fault, await Newest(window));
        window.Close();
    });

    [Fact]
    public void Why_a_conversation_cannot_go_on_can_be_copied_and_where_it_goes_on_is_no_message() => OnWindowThread(async () =>
    {
        foreach (var refusal in new[] { "Its folder is gone.", null })
        {
            var backend = new FakeBackend { Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Hello")], false), Resuming = c => new(refusal, c.Folder) };
            var model = new ChatModel(backend, ChatModelTests.Made, now: () => AppTests.Now);
            var window = await OpenReader(model);
            await Until(window, () => model.ResumeText.Length > 0);
            var text = (TextBlock)window.FindName("ResumeText");
            Assert.True(text.IsVisible);
            Assert.Equal((refusal is not null, refusal is not null), (Messages.IsMessage(text), RightClick(text)));
            if (refusal is not null) Assert.Equal(refusal, await Newest(window));
            window.Close();
        }
    });

    [Fact]
    public void A_look_for_old_conversations_is_heard_only_when_the_person_asked_or_it_fails() => OnWindowThread(async () =>
    {
        var (backend, clock) = (new FakeBackend(), new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.Conversations);
        await Idle(window);
        Task<List<UIElement>> Look() => Heard(async () =>
        {
            clock.Now += TimeSpan.FromHours(7);
            await model.OldChats.LookAsync();
            await Idle(window);
        });
        Assert.Equal([page.KeepState], await Heard(async () => { model.OldChats.IsOn = true; await Until(window, () => model.OldChats.State.Length > 0); await Idle(window); }));
        var before = model.OldChats.State;
        Assert.Empty(await Look());
        Assert.NotEqual(before, model.OldChats.State);
        backend.KeepProblem = new GraftException("The disk is full.");
        Assert.Equal([page.KeepState], await Look());
        Assert.Contains("The disk is full.", await Newest(window));
        // The same again is no news.
        Assert.Empty(await Look());
        window.Close();
    });
}
