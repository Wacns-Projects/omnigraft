using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Help and about, copying a message, and a start that Windows blocks.
public sealed partial class TokensWindowTests
{
    [ThreadStatic] internal static List<string>? messagesCopied;

    /// For every test, as in the app. None may touch the clipboard of whoever works here.
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void ListenForMessages()
    {
        Messages.Copy = text => (messagesCopied ??= []).Add(text);
        Messages.Clock = () => DateTime.UtcNow + messagesLater;
        // Whatever is done on this PC meanwhile.
        Messages.Elsewhere = _ => (false, 0);
        Messages.Listen();
    }

    internal static async Task<(PageWindow Window, SettingsPage Page, MainModel Model)> SettingsOf(IBackend backend, Func<SettingsPage, SettingCategory> category)
    {
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(category(page));
        await Idle(window);
        return (window, page, model);
    }

    internal static async Task PressCopy(Window window)
    {
        var keys = new byte[256];
        keys[0x11] = keys[0xA2] = keys[0x10] = keys[0xA0] = 0x80;
        SetKeyboardState(keys);
        try { (FocusManager.GetFocusedElement(window) as UIElement ?? window).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.C) { RoutedEvent = Keyboard.KeyDownEvent }); }
        finally { SetKeyboardState(new byte[256]); }
        await Idle(window);
    }

    /// What WPF does with a right click. Says whether a menu came of it.
    internal static bool RightClick(TextBlock on, object? part = null)
    {
        var made = typeof(ContextMenuEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).OrderBy(c => c.GetParameters().Length).First();
        var e = (ContextMenuEventArgs)made.Invoke([.. made.GetParameters().Select(p => p.ParameterType == typeof(bool) ? true : p.ParameterType == typeof(double) ? 1.0 : part ?? on)]);
        on.RaiseEvent(e);
        return e.Handled;
    }

    [Fact]
    public void Every_message_can_be_copied_with_the_same_key_the_newest_first() => OnWindowThread(async () =>
    {
        messagesCopied = [];
        var (model, window) = await OpenFrame();
        await PressCopy(window);
        model.Say("The folder is gone.", true);
        await Idle(window);
        MainWindow.Announce(window.MessageText);
        messagesCopied.Clear();
        await PressCopy(window);
        Assert.Equal(["The folder is gone."], messagesCopied);
        // Pressed again it goes on through the others, and each is a message that is on screen.
        await PressCopy(window);
        Assert.NotEqual("The folder is gone.", messagesCopied[1]);
        Assert.Contains(Inside<TextBlock>(window), t => t.IsVisible && t.Text.Trim() == messagesCopied[1]);
        // One that is read out now goes before the urgent one that was there already.
        var newest = Inside<TextBlock>(window).Last(t => Messages.IsMessage(t) && t != window.MessageText);
        MainWindow.Announce(newest);
        await PressCopy(window);
        Assert.Equal(newest.Text.Trim(), messagesCopied[2]);
        window.Close();
    });

    [Fact]
    public void A_right_click_on_a_message_offers_to_copy_it_and_on_other_text_nothing() => OnWindowThread(async () =>
    {
        messagesCopied = [];
        var (model, window) = await OpenFrame();
        model.Say("The folder is gone.", true);
        await Idle(window);
        Assert.True(RightClick(window.MessageText));
        var item = Assert.IsType<MenuItem>(Assert.Single(Messages.MenuFor(window.MessageText).Items));
        Assert.Equal(("_Copy message", "Ctrl+Shift+C"), (item.Header, item.InputGestureText));
        item.RaiseEvent(new(MenuItem.ClickEvent));
        Assert.Equal(["The folder is gone."], messagesCopied);
        // A page in the menu has a menu of its own.
        Assert.False(RightClick(Inside<TextBlock>(window).First(t => t.IsVisible && t.Text.Length > 0 && !Messages.IsMessage(t) && MenuDrag.LineAt(t) is null)));
        window.Close();
        // What has a menu of its own, such as the line of an account, keeps that.
        var text = new TextBlock { Text = "Couldn’t be read." };
        Messages.SetIsMessage(text, true);
        var holder = new Border { Child = text };
        var plain = new Window { Content = holder, Left = -20_000, Top = 0, Width = 200, Height = 200, WindowStartupLocation = WindowStartupLocation.Manual };
        plain.Show();
        await Idle(plain);
        Assert.True(RightClick(text));
        holder.ContextMenu = new();
        Assert.False(RightClick(text));
        plain.Close();
    });

    [Fact]
    public void A_failed_check_of_the_usage_can_be_copied_too() => OnWindowThread(async () =>
    {
        messagesCopied = [];
        var (window, page, model) = await SettingsOf(new FakeBackend(), p => p.Help);
        await PressCopy(window);
        Assert.Empty(messagesCopied);
        window.Close();
        var backend = new FakeBackend { UsageProblem = new GraftException("The sign-in has run out.") };
        var (loaded, frame) = await OpenFrame(backend);
        await loaded.RefreshAsync();
        await Idle(frame);
        for (var i = 0; i < 12 && !messagesCopied.Any(m => m.Contains("The sign-in has run out.")); i++) await PressCopy(frame);
        Assert.Contains(messagesCopied, m => m.Contains("The sign-in has run out."));
        frame.Close();
    });

    [Fact]
    public void Help_and_about_leads_to_the_report_the_news_the_source_the_licence_and_the_credits() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var (window, page, _) = await SettingsOf(backend, p => p.Help);
        var (help, shown) = (page.HelpPart, new List<Window>());
        help.Show = shown.Add;
        foreach (var button in new[] { help.ReportButton, help.NewsButton, help.LicenceButton, help.CreditsButton }) Press(button);
        Assert.Equal([typeof(ReportDialog), typeof(NewsWindow), typeof(LegalWindow), typeof(LegalWindow)], shown.Select(w => w.GetType()));
        Assert.Equal(["Licence of OmniGraft", "Credits and licences"], shown.Skip(2).Select(w => w.Title));
        Press(help.ProjectButton);
        for (var i = 0; backend.Shown.Count == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Equal(["https://github.com/Wacns-Projects/omnigraft"], backend.Shown);
        backend.ShowProblem = new GraftException("There is no browser.");
        Press(help.ProjectButton);
        for (var i = 0; help.ProjectText.Text.Length == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Contains("There is no browser.", help.ProjectText.Text);
        Assert.Contains(Inside<SettingLine>(page.Help), l => l.Note == MainModel.VersionText);
        Assert.Equal(help.ReportButton, page.Find("support").Select(f => f.Setting.Line!.Content).First());
        foreach (var each in shown) each.Close();
        window.Close();
    });

    [Fact]
    public void The_report_is_shown_whole_before_it_is_copied_saved_or_taken_to_GitHub() => OnWindowThread(async () =>
    {
        const string name = "jane.doe@example.org";
        var backend = new FakeBackend
        {
            StartsWithWindows = true, StartIsBlocked = true, UsageProblem = new GraftException($"{name} can't be read"),
            Checking = () => new(Enum.GetValues<Provider>().Select(p => new AppCheck(p, $@"C:\Users\{name}\app.exe", "1.2.3 " + name, null, null, null)).ToList(), $@"C:\Users\{name}", true, null, 1, name),
        };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var file = Path.Combine(Directory.CreateTempSubdirectory("omnigraft-test-").FullName, "report.txt");
        var copied = new List<string>();
        var dialog = new ReportDialog(model) { Copy = copied.Add, AskForFile = () => file, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        Assert.False(dialog.CopyButton.IsEnabled || dialog.SaveButton.IsEnabled || dialog.IssueButton.IsEnabled);
        await dialog.Looked;
        await Idle(dialog);
        var text = dialog.ReportText.Text;
        Assert.Contains("Claude\n  App: 1.2.3\n", text.ReplaceLineEndings("\n"));
        Assert.Contains("last usage check failed for", text);
        Assert.Contains("yes, but Windows blocks it", text);
        Assert.DoesNotContain("jane", text);
        Assert.DoesNotContain(model.AllRows.First(r => r.IsExtra).Name + " ", text);
        Press(dialog.CopyButton);
        Assert.Equal((text.ReplaceLineEndings("\n"), "Copied."), (Assert.Single(copied), dialog.Status.Text));
        Press(dialog.SaveButton);
        Assert.Equal(text.ReplaceLineEndings("\n"), File.ReadAllText(file).ReplaceLineEndings("\n"));
        Assert.Equal("Saved as “report.txt”.", dialog.Status.Text);
        dialog.AskForFile = () => null;
        Press(dialog.SaveButton);
        Assert.Equal("", dialog.Status.Text);
        Assert.Empty(backend.Shown);
        Press(dialog.IssueButton);
        for (var i = 0; backend.Shown.Count == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.StartsWith("https://github.com/Wacns-Projects/omnigraft/issues/new?template=bug.yml&", Assert.Single(backend.Shown));
        Assert.Equal(text.ReplaceLineEndings("\n"), Uri.UnescapeDataString(backend.Shown[0][(backend.Shown[0].IndexOf("&doctor=") + 8)..]));
        dialog.Copy = _ => throw new ExternalException();
        Press(dialog.CopyButton);
        Assert.Contains("Another program is using the clipboard", dialog.Status.Text);
        dialog.Close();
        Directory.Delete(Path.GetDirectoryName(file)!, true);
    });

    [Fact]
    public void A_start_that_Windows_blocks_is_said_beside_the_switch_and_looked_at_again() => OnWindowThread(async () =>
    {
        var backend = new FakeBackend { StartIsBlocked = true };
        var (window, page, model) = await SettingsOf(backend, p => p.WindowsAndUpdates);
        // Off is off, whoever wants it.
        Assert.False(page.BlockedPart.IsVisible);
        // It is read out when it appears, by the switch or while the page is open, and not each time the page is opened.
        var told = new List<UIElement>();
        void Note(UIElement text) => told.Add(text);
        MainWindow.Announced += Note;
        model.StartsWithWindows = true;
        await Idle(window);
        Assert.True(page.BlockedPart.IsVisible);
        Assert.Equal([page.BlockedText], told);
        page.Choose(page.Help);
        page.Choose(page.WindowsAndUpdates);
        model.LookAtStart();
        await Idle(window);
        Assert.Single(told);
        MainWindow.Announced -= Note;
        Press(page.StartupButton);
        for (var i = 0; backend.Shown.Count == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Equal(["startup apps"], backend.Shown);
        backend.ShowProblem = new GraftException("Not now.");
        Press(page.StartupButton);
        for (var i = 0; model.StartAnswer.Length == 0; i++) { Assert.True(i < 500); await Task.Delay(10); }
        Assert.Contains("Not now.", page.StartupText.Text);
        backend.StartIsBlocked = false;
        typeof(Window).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [EventArgs.Empty]);
        await Idle(window);
        Assert.False(page.BlockedPart.IsVisible);
        window.Close();
    });

    [Fact]
    public void The_credits_name_everything_that_the_notices_do()
    {
        var parts = LegalText.Credits();
        Assert.Equal(["Claude Graft", "Codex Account Switcher", "Velopack", "ZstdSharp and Zstandard", "Microsoft Edge WebView2", "xterm.js", "Whisper.net and whisper.cpp", "Microsoft Visual C++ Runtime", ".NET", "NuGet packages"], parts.Where(p => p.Part == LegalPart.Heading).Select(p => p.Text));
        Assert.Contains((LegalPart.Terms, "Copyright (c) 2026 Aaditya Vitthal More"), parts);
        Assert.Contains(parts, p => p.Part == LegalPart.Item && p.Text.StartsWith("Velopack, version "));
        Assert.DoesNotContain(parts, p => p.Text.Contains("```") || p.Text.Contains('|') || p.Text.Contains("]("));
        Assert.Equal("MIT License", LegalText.Licence()[0].Text);
        Assert.Contains(LegalText.Licence(), p => p.Text.StartsWith("Permission is hereby granted, free of charge, to any person"));
    }

    [Fact]
    public void OmniGrafts_own_files_are_one_line_and_its_list_deletes_only_what_is_chosen() => OnWindowThread(async () =>
    {
        var (window, page, model) = await Settings();
        page.Choose(page.Storage);
        await Until(window, () => model.Storage.CanShowOwn);
        await Idle(window);
        var (box, answer, asked) = (page.StoragePart, (Func<OwnLine, bool>)(_ => false), new List<IReadOnlyList<OwnLine>>());
        box.AskOwn = lines => { asked.Add(lines); foreach (var line in lines) line.Chosen = answer(line); return true; };
        // One line, below the folders of removed accounts, where more can be freed.
        Assert.Single(Inside<SettingLine>(box.OwnCard));
        Assert.True(box.OwnCard.TranslatePoint(new(), box).Y > box.LeftCard.TranslatePoint(new(), box).Y + box.LeftCard.ActualHeight - 1);
        Assert.Equal("418 MB in all. 3.0 MB of it, logs and leftovers, can be deleted.", model.Storage.OwnNote);
        var before = model.Storage.Total;
        async Task PressOwn()
        {
            Press(box.OwnButton);
            await Until(window, () => model.Storage.CanMeasure);
            await Idle(window);
        }
        await PressOwn();
        Assert.Equal((Enum.GetValues<OwnKind>().Length - 1, before, ""), (asked.Single().Count, model.Storage.Total, model.Storage.OwnState));
        // Even an answer that asks for all of it takes only what can be deleted.
        answer = _ => true;
        await PressOwn();
        Assert.Equal("3.0 MB deleted.", model.Storage.OwnState);
        Assert.Equal("415 MB in all. There are no logs or leftovers to delete now.", model.Storage.OwnNote);
        // The list can still be looked at.
        Assert.True(box.OwnButton.IsEnabled);
        await PressOwn();
        Assert.DoesNotContain(asked[^1], l => l.CanChoose);
        window.Close();
    });

    [Theory]
    [InlineData("kept conversations")] [InlineData("exports")] [InlineData("counted tokens")] [InlineData("past limits")] [InlineData("backups")] [InlineData("speech model")]
    [InlineData("logs")] [InlineData("leftovers")] [InlineData("unknown accounts")] [InlineData("clean up")]
    public void The_kinds_of_own_files_are_found_though_they_stand_only_in_the_list(string typed) => OnWindowThread(async () =>
    {
        var (window, page, _) = await Settings();
        Assert.Contains("OmniGraft’s own files", page.Find(typed).Select(f => f.Setting.Name));
        // Whoever looks for those wants the place where they are cleared.
        Assert.DoesNotContain("OmniGraft’s own files", page.Find("notifications").Select(f => f.Setting.Name));
        window.Close();
    });

    [Fact]
    public void The_list_of_own_files_starts_at_Cancel_with_nothing_chosen_and_says_what_is_lost() => OnWindowThread(async () =>
    {
        var lines = StorageModel.OwnLines(DemoBackend.OwnFiles);
        var dialog = new CachesDialog(CachesDialog.Own, lines) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await Idle(dialog);
        Assert.True(dialog.Cancel.IsDefault && dialog.Cancel.IsCancel && dialog.Cancel.IsFocused);
        Assert.False(dialog.Accept.IsEnabled);
        // Only what can be deleted has a box. The rest is there to read, and the keyboard can move it.
        var boxes = Inside<CheckBox>(dialog).ToList();
        Assert.Equal([OwnKind.Leftovers, OwnKind.Logs], boxes.Select(b => ((OwnLine)b.DataContext).Kind));
        Assert.Equal(["Speech model", "Kept conversations"], dialog.StaysList.Items.Cast<OwnLine>().Take(2).Select(l => l.Name));
        Assert.True(dialog.Scroller.Focusable);
        foreach (var box in boxes) box.IsChecked = true;
        Assert.Equal((true, "Delete 3.0 MB"), (dialog.Accept.IsEnabled, dialog.Accept.Content));
        Assert.Contains("look back", lines.Single(l => l.Kind == OwnKind.Logs).Text);
        // It says where that list can be cleared instead.
        Assert.Contains("Settings, Notifications", dialog.StaysList.Items.Cast<OwnLine>().Single(l => l.Kind == OwnKind.Notices).Text);
        dialog.Close();
        dialog = new(CachesDialog.Own, StorageModel.OwnLines(new Dictionary<OwnKind, long> { [OwnKind.Lists] = 5 })) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await Idle(dialog);
        Assert.Equal((false, "Close", false), (dialog.Accept.IsVisible, dialog.Cancel.Content, dialog.CanGo.IsVisible));
        dialog.Close();
    });

    [Fact]
    public void The_same_message_goes_on_to_the_next_one_after_the_note_beside_it_is_gone() => OnWindowThread(async () =>
    {
        messagesCopied = [];
        var (model, window) = await OpenFrame();
        model.Say("The folder is gone.", true);
        await Idle(window);
        MainWindow.Announce(window.MessageText);
        await PressCopy(window);
        Messages.Answer!.IsOpen = false;
        await PressCopy(window);
        Assert.Equal((2, "The folder is gone."), (messagesCopied.Count, messagesCopied[0]));
        Assert.NotEqual("The folder is gone.", messagesCopied[1]);
        // A right click copies one message, and changes nothing for the key.
        ((MenuItem)Messages.MenuFor(window.MessageText).Items[0]).RaiseEvent(new(MenuItem.ClickEvent));
        MainWindow.Announce(window.MessageText);
        await PressCopy(window);
        Assert.Equal("The folder is gone.", messagesCopied[^1]);
        window.Close();
    });

    /// The names of the menu that is open now, wherever it belongs.
    private static List<string> OpenMenu() => [.. PresentationSource.CurrentSources.Cast<PresentationSource>().Where(s => s.Dispatcher == System.Windows.Threading.Dispatcher.CurrentDispatcher && s.RootVisual is not null)
        .SelectMany(s => Inside<ContextMenu>(s.RootVisual)).Where(m => m.IsOpen).SelectMany(m => m.Items.OfType<MenuItem>()).Select(i => i.Header as string ?? "")];

    [Fact]
    public void A_right_click_on_the_warning_of_a_conversation_still_opens_the_menu_of_the_conversation() => OnWindowThread(async () =>
    {
        var (_, _, window, page, chats) = await OpenChats(3, (chat, now) => chat with { EndsOn = now.AddDays(1), File = Path.Combine(TokenRecords.Home(chat.Home), chat.Id + ".jsonl") });
        page.List.SelectedIndex = 0;
        await Settle(window);
        var row = (UIElement)page.List.ItemContainerGenerator.ContainerFromIndex(0);
        var text = Inside<TextBlock>(row).First(t => t.IsVisible && t.Text.Length > 0 && t.Text == chats.Rows[0].Warning);
        Assert.True(Messages.IsMessage(text));
        Assert.True(RightClick(text));
        await Idle(window);
        var names = OpenMenu();
        Assert.NotEmpty(names);
        Assert.DoesNotContain("_Copy message", names);
        window.Close();
    });

    [Fact]
    public void Every_message_is_read_out_in_the_one_way_that_makes_it_the_newest()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "OmniGraft.slnx"))) folder = folder.Parent;
        var source = Path.Combine(folder.FullName, "src", "OmniGraft.App");
        Assert.Equal(["MainWindow.xaml.cs"], Directory.GetFiles(source, "*.cs").Where(f => File.ReadAllText(f).Contains("LiveRegionChanged")).Select(Path.GetFileName));
    }

    [Fact]
    public void The_answer_of_a_folder_in_storage_and_of_the_tray_panel_is_the_newest_message() => OnWindowThread(async () =>
    {
        messagesCopied = [];
        var (window, page, model) = await Settings();
        page.Choose(page.Storage);
        await Until(window, () => model.Storage.CanClean);
        await Idle(window);
        // Both folders have an answer then, and the lower one is the newer.
        var told = new List<UIElement>();
        void Note(UIElement text) => told.Add(text);
        MainWindow.Announced += Note;
        foreach (var button in Inside<Button>(page.StoragePart.LeftCard).Where(b => (string)b.Content == "Open folder").ToList()) { Press(button); await Idle(window); }
        MainWindow.Announced -= Note;
        Assert.Equal(model.Storage.Left, told.Cast<TextBlock>().Select(t => t.DataContext));
        Assert.All(told.Cast<TextBlock>(), t => Assert.Equal(((LeftLine)t.DataContext).Answer, t.Text));
        await PressCopy(window);
        Assert.Equal(told[1], Messages.Answer!.PlacementTarget);
        Assert.Equal([model.Storage.Left[1].Answer], messagesCopied);
        window.Close();

        var panel = new TrayPanel(model, () => { }) { Left = -20_000, Top = 0 };
        panel.Show();
        await Idle(panel);
        told.Clear();
        MainWindow.Announced += Note;
        await model.RefreshAsync(asked: true);
        await Idle(panel);
        MainWindow.Announced -= Note;
        Assert.Contains(panel.RefreshText, told);
        Assert.True(Messages.IsMessage(panel.RefreshText));
        panel.Hide();
        panel.Close();
    });

    [Fact]
    public void A_text_that_announces_itself_is_read_out_when_it_changes_but_not_when_its_window_opens() => OnWindowThread(async () =>
    {
        var (told, dialog) = (new List<UIElement>(), new TrayAccountsDialog(new MainModel(new FakeBackend())) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual });
        void Note(UIElement text) => told.Add(text);
        MainWindow.Announced += Note;
        try
        {
            dialog.Show();
            await Idle(dialog);
            Assert.NotEqual("", dialog.State.Text);
            Assert.Empty(told);
            dialog.State.Text = "8 are ticked.";
            await Idle(dialog);
            Assert.Equal([dialog.State], told);
            dialog.State.Text = "";
            await Idle(dialog);
            Assert.Single(told);
            // The same answer to the next press is an answer too.
            dialog.State.Text = "8 are ticked.";
            await Idle(dialog);
            Assert.Equal(2, told.Count);
        }
        finally { MainWindow.Announced -= Note; }
        dialog.Close();
    });

    [Fact]
    public void Texts_that_nothing_else_reads_out_announce_themselves()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "OmniGraft.slnx"))) folder = folder.Parent;
        var its = Directory.GetFiles(Path.Combine(folder.FullName, "src", "OmniGraft.App"), "*.xaml")
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "x:Name=\"(\\w+)\" local:Messages.Announces=\"True\"").Select(m => $"{Path.GetFileNameWithoutExtension(f)}.{m.Groups[1].Value}"));
        Assert.Equal(["DictationBox.NamesProblem", "DictationBox.PastProblem", "DictationBox.ShortcutsProblem", "ExportAccountsDialog.Note", "SettingsPage.FrontState", "SettingsPage.MessageSummary", "SettingsPage.NoticesProblem", "SettingsPage.QuietState", "SettingsPage.TerminalState", "TrayAccountsDialog.State"], its.Order());
    }

    [Fact]
    public void Why_details_were_not_saved_and_whether_the_PC_stays_awake_are_read_out() => OnWindowThread(async () =>
    {
        var told = new List<UIElement>();
        void Note(UIElement text) => told.Add(text);
        var backend = new FakeBackend { DescribeProblem = new GraftException("Not now.") };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var dialog = new DetailsDialog(null, model, model.Rows.First(r => r.IsExtra)) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await Idle(dialog);
        var window = new PageWindow(new AgentsPage(model.Agents())) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        MainWindow.Announced += Note;
        try
        {
            Press(dialog.Accept);
            await Until(dialog, () => dialog.Problem.Text.Length > 0);
            Assert.Equal([dialog.Problem], told);
            // Only now, as the page reads out its own status too, whenever that is there.
            window.Show();
            await Idle(window);
            var awake = (TextBlock)window.FindName("AwakeText");
            told.Clear();
            model.Awake.Choice = 2;
            await Until(window, () => told.Contains(awake));
            model.Awake.Choice = Awake.WhileWorking;
            await model.Awake.Begun;
            await Idle(window);
            told.Clear();
            // An agent begins, which nobody waits to hear.
            backend.Sessions = _ => [new(backend.Accounts().First(a => a.Name == "work"), "a", AgentState.Working, null) { Folder = @"C:\work\shop", Written = AppTests.Now }];
            var before = model.Awake.Status;
            await model.Awake.LookAsync();
            await Idle(window);
            Assert.NotEqual(before, model.Awake.Status);
            Assert.DoesNotContain(awake, told);
            model.Awake.Choice = Awake.No;
        }
        finally { MainWindow.Announced -= Note; }
        dialog.Close();
        window.Close();
    });

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.25)]
    public void The_answer_to_a_button_of_the_report_is_in_sight_however_low_the_window_is(double scale) => OnWindowThread(() => WithText(scale, async () =>
    {
        var backend = new FakeBackend { Checking = () => new(Enum.GetValues<Provider>().Select(p => new AppCheck(p, "x", "1.2.3", null, null, null)).ToList(), "x", true, null, 1, null) };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var dialog = new ReportDialog(model) { Copy = _ => { }, AskForFile = () => null, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        await dialog.Looked;
        (dialog.SizeToContent, dialog.Height) = (SizeToContent.Manual, 330 * scale);
        await Idle(dialog);
        Assert.True(dialog.Scroller.ScrollableHeight > 0);
        bool InSight(FrameworkElement part, FrameworkElement of) => part.IsVisible && part.ActualHeight > 0 && part.TranslatePoint(new(), of).Y >= -1 && part.TranslatePoint(new(0, part.ActualHeight), of).Y <= of.ActualHeight + 1;
        dialog.Scroller.ScrollToTop();
        await Idle(dialog);
        Press(dialog.CopyButton);
        await Idle(dialog);
        Assert.Equal("Copied.", dialog.Status.Text);
        Assert.True(InSight(dialog.Status, dialog.Scroller), "Copied");
        backend.LogLines.Add("2026-12-25 10:00:00  app  started");
        dialog.Scroller.ScrollToTop();
        await Idle(dialog);
        dialog.LogBox.IsChecked = true;
        await Until(dialog, () => dialog.Status.Text.StartsWith("Added 1 line"));
        await Idle(dialog);
        Assert.True(InSight(dialog.Status, dialog.Scroller), "Added");
        backend.ShowProblem = new System.ComponentModel.Win32Exception(2, @"An error occurred trying to start process 'https://x' with working directory 'C:\Users\jane'.");
        dialog.Scroller.ScrollToTop();
        Press(dialog.IssueButton);
        await Until(dialog, () => dialog.IssueStatus.Text.Length > 0);
        await Idle(dialog);
        Assert.True(InSight(dialog.IssueStatus, dialog.Root), "GitHub");
        Assert.InRange(dialog.IssueButton.TranslatePoint(new(), dialog.IssueStatus).Y, 0, dialog.IssueStatus.ActualHeight + 40);
        // What went wrong without what Windows adds to it, and what to do instead.
        Assert.Contains("Windows said: ", dialog.IssueStatus.Text);
        Assert.DoesNotContain("jane", dialog.IssueStatus.Text);
        Assert.DoesNotContain("https", dialog.IssueStatus.Text);
        Assert.Contains("Copy the report instead", dialog.IssueStatus.Text);
        Assert.Equal("", dialog.Status.Text);
        dialog.Close();
    }));

    [Fact]
    public async Task A_report_from_a_list_that_cannot_be_read_does_not_say_that_there_are_no_accounts()
    {
        var checkup = new Checkup([new(Provider.Claude, null, null, null, null, null)], "x", true, null, 0, "broken");
        var model = new MainModel(new FakeBackend { ListProblem = new GraftException("Broken."), Checking = () => checkup });
        await model.LoadAsync();
        Assert.Contains("  Accounts: not known", (await model.ReportAsync()).Text);
        model = new MainModel(new FakeBackend { Checking = () => checkup });
        await model.LoadAsync();
        Assert.Matches("  Accounts: [1-9]", (await model.ReportAsync()).Text);
    }
}
