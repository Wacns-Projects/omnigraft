using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task<(FakeBackend Backend, MainModel Model, AccountRow Row)> WithTerminals()
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend);
        await model.LoadAsync();
        return (backend, model, model.Rows.First(r => r.OpensApart));
    }

    private static async Task Show(Window window)
    {
        (window.Left, window.Top, window.WindowStartupLocation) = (-20_000, 0, WindowStartupLocation.Manual);
        window.Show();
        await Soon(window, () => window is not StartDialog start || start.Parts.IsEnabled || start.SaveProblem.IsVisible);
    }

    private static async Task Soon(Window window, Func<bool> isSo, [CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        await Until(window, isSo, what);
        Assert.True(isSo(), $"It didn’t stay: {what}");
    }

    [Fact]
    public void Terminal_options_show_the_command_and_save_it_for_one_account() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        backend.Starts[row.Account.Name] = new() { Variables = [new("OLD", null)] };
        var dialog = new StartDialog(null, model, row);
        await Show(dialog);
        Assert.Equal(Apps.CliName(row.Account.Provider), dialog.CommandText.Text);
        dialog.OptionsBox.Text = "--model \"a b\"";
        Assert.EndsWith(" --model 'a b'", dialog.CommandText.Text);
        Assert.False(dialog.OptionsNews.IsVisible);
        dialog.OptionsBox.Text = "--yolo";
        dialog.UpdateLayout();
        Assert.True(dialog.OptionsNews.IsVisible && dialog.CautionSign.IsVisible);
        Assert.Contains("without asking you", dialog.OptionsText.Text);
        // One that can't be used isn't saved.
        dialog.OptionsBox.Text = "\"open";
        await dialog.SaveAsync();
        Assert.True(dialog.IsVisible);
        Assert.False(dialog.CautionSign.IsVisible);
        dialog.OptionsBox.Text = "--verbose";
        dialog.FolderBox.Text = @"C:\gone";
        await dialog.SaveAsync();
        Assert.Contains("isn’t there any more", dialog.FolderProblem.Text);
        Assert.True(dialog.FolderProblem.IsVisible);
        dialog.FolderBox.Text = "\"C:\\work\"";
        Assert.False(dialog.FolderProblem.IsVisible);
        // Typed and not added yet.
        dialog.NameBox.Text = "ANTHROPIC_BASE_URL";
        dialog.ValueBox.Password = "secret-4";
        await dialog.SaveAsync();
        Assert.Contains("who pays", dialog.VariableProblem.Text);
        Assert.DoesNotContain("secret-4", dialog.VariableProblem.Text);
        dialog.NameBox.Text = "MY_VALUE";
        Assert.True(dialog.TryAdd());
        Assert.Equal("", dialog.ValueBox.Password);
        dialog.UpdateLayout();
        Assert.DoesNotContain(Inside<TextBlock>(dialog).Select(t => t.Text).Concat(Inside<TextBox>(dialog).Select(t => t.Text)), t => t.Contains("secret-4"));
        Assert.Contains("OLD, MY_VALUE, values hidden", dialog.RunText.Text);
        Assert.False(backend.Starts[row.Account.Name].Options.Length > 0);
        await dialog.SaveAsync();
        Assert.False(dialog.IsVisible);
        var saved = backend.Starts[row.Account.Name];
        Assert.Equal((@"C:\work", "--verbose"), (saved.Folder, saved.Options));
        Assert.Equal([("OLD", null), ("MY_VALUE", "secret-4")], saved.Variables.Select(v => (v.Name, v.Value)));
        Assert.Single(backend.Starts);
    });

    [Fact]
    public void What_the_options_lead_to_is_in_sight_in_a_low_window() => OnWindowThread(async () =>
    {
        var (_, model, row) = await WithTerminals();
        var dialog = new StartDialog(null, model, row) { MaxHeight = 420 };
        await Show(dialog);
        bool IsSeen(FrameworkElement part) => part.IsVisible && part.TransformToAncestor(dialog.Scroller).Transform(new()).Y is var top && top >= 0 && top + part.ActualHeight <= dialog.Scroller.ViewportHeight + 1;
        Assert.False(IsSeen(dialog.CommandText));
        dialog.OptionsBox.Focus();
        dialog.OptionsBox.Text = "--yolo";
        await Soon(dialog, () => IsSeen(dialog.CommandText));
        Assert.True(IsSeen(dialog.OptionsText) && IsSeen(dialog.OptionsBox));
    });

    [Fact]
    public void A_value_is_never_cut() => OnWindowThread(async () =>
    {
        var (_, model, row) = await WithTerminals();
        var dialog = new StartDialog(null, model, row);
        await Show(dialog);
        // What WPF raises before it puts a pasted text in. The clipboard of the person isn't touched.
        DataObjectPastingEventArgs Paste(string text) { var e = new DataObjectPastingEventArgs(new DataObject(text), false, DataFormats.UnicodeText); dialog.ValueBox.RaiseEvent(e); return e; }
        Assert.False(Paste("one line").CommandCancelled);
        Assert.False(dialog.VariableProblem.IsVisible);
        Assert.True(Paste("line one\r\nline two").CommandCancelled);
        Assert.Contains("line breaks", dialog.VariableProblem.Text);
        Assert.True(dialog.VariableProblem.IsVisible);
        // Or a paste would be cut before anything could be said about it.
        Assert.Equal((0, 0), (dialog.ValueBox.MaxLength, dialog.OptionsBox.MaxLength));
        dialog.OptionsBox.Text = "--" + new string('x', StartOptions.Longest);
        Assert.Contains("too long", dialog.OptionsText.Text);
        dialog.NameBox.Text = "MY_VALUE";
        dialog.ValueBox.Password = new('x', StartVariables.LongestValue + 1);
        Assert.False(dialog.TryAdd());
        Assert.Contains("too long", dialog.VariableProblem.Text);
        dialog.Close();
    });

    [Fact]
    public void What_didnt_change_is_saved_again_as_it_was() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        backend.Starts[row.Account.Name] = new() { Folder = @"C:\gone", Options = "--verbose", Level = "strictest" };
        var dialog = new StartDialog(null, model, row);
        await Show(dialog);
        Assert.Contains("without arguments", dialog.Scope.Text);
        Assert.Contains("a conversation is continued", dialog.Scope.Text);
        Assert.Equal("Set by a newer version", ((Choice<string>)dialog.LevelChoice.SelectedItem).Value);
        Assert.Contains("the command won’t start", dialog.LevelLine.Note);
        Assert.DoesNotContain("--verbose", dialog.CommandText.Text);
        dialog.OptionsBox.Text = "--debug";
        await dialog.SaveAsync();
        Assert.False(dialog.IsVisible);
        var saved = backend.Starts[row.Account.Name];
        Assert.Equal((@"C:\gone", "--debug", "strictest"), (saved.Folder, saved.Options, saved.Level));
    });

    [Fact]
    public void The_last_choice_of_a_terminal_wins() => OnWindowThread(async () =>
    {
        var (backend, model, _) = await WithTerminals();
        await model.Terminal.LookAsync();
        async Task Try(string first, string second)
        {
            using var isGoing = new ManualResetEventSlim();
            var saved = new ConcurrentQueue<string>();
            backend.SavingTerminal = key => { if (key == first) isGoing.Wait(TimeSpan.FromSeconds(20)); saved.Enqueue(key); };
            model.Terminal.Key = first;
            model.Terminal.Key = second;
            await Task.Delay(100);
            isGoing.Set();
            for (var i = 0; saved.Count < 2 || backend.Terminal != second; i++) { Assert.True(i < 1500, $"Saved {string.Join(", ", saved)}, and now it is {backend.Terminal}."); await Task.Delay(10); }
            // Time enough to change it back.
            await Task.Delay(100);
            backend.SavingTerminal = null;
            Assert.Equal([first, second], saved);
            Assert.Equal((second, second), (backend.Terminal, model.Terminal.Key));
        }
        // Back to what it was, and on to another one.
        await Try("pwsh", "");
        await Try("pwsh", "wt");
    });

    [Fact]
    public void A_terminal_opens_in_one_of_the_last_folders() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        backend.LastFolders.AddRange([@"C:\gone", @"C:\work"]);
        var dialog = new TerminalFolderDialog(null, model, row);
        await Show(dialog);
        await Soon(dialog, () => dialog.List.HasItems);
        var buttons = Inside<Button>(dialog.List).ToList();
        Assert.Equal(["C:\\gone isn’t there any more.", @"C:\work"], buttons.Select(b => ((FolderLine)b.DataContext).Under));
        backend.TerminalProblem = new GraftException("It is gone.");
        buttons[0].RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => dialog.ProblemText.IsVisible);
        Assert.Equal("It is gone.", dialog.ProblemText.Text);
        backend.TerminalProblem = null;
        buttons[1].RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => !dialog.IsVisible);
        Assert.Equal((row.Account.Name, @"C:\work"), Assert.Single(backend.OpenedTerminals));
    });

    [Fact]
    public void Remote_control_opens_in_the_chosen_folder_and_says_who_can_use_it() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        var dialog = new TerminalFolderDialog(null, model, row, forRemote: true);
        await Show(dialog);
        Assert.Contains("claude.ai", dialog.About.Text);
        await dialog.OpenAsync(@"C:\work");
        Assert.Equal((row.Account.Name, @"C:\work"), Assert.Single(backend.Remote));
        Assert.Empty(backend.OpenedTerminals);
        Assert.False(dialog.IsVisible);
    });

    [Fact]
    public void A_proxy_is_found_judged_and_saved_with_the_account() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        backend.Proxies = ["http://127.0.0.1:7897"];
        var dialog = new StartDialog(null, model, row);
        await Show(dialog);
        await Soon(dialog, () => dialog.Parts.IsEnabled);
        dialog.ProxyBox.Text = "socks5://127.0.0.1:1";
        await dialog.SaveAsync();
        Assert.True(dialog.IsVisible && dialog.ProxyText.IsVisible);
        dialog.FindButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => dialog.ProxyBox.Text == "http://127.0.0.1:7897");
        await dialog.SaveAsync();
        Assert.False(dialog.IsVisible);
        Assert.Equal("http://127.0.0.1:7897", (await model.StartOfAsync(row)).Proxy);
    });

    [Fact]
    public void What_came_of_opening_a_terminal_stands_beside_the_account() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        backend.TerminalProblem = new GraftException("PowerShell 7 is gone.");
        await model.OpenTerminalAsync(row);
        Assert.Equal("PowerShell 7 is gone.", row.Opened);
        backend.TerminalProblem = null;
        await model.OpenTerminalAsync(row);
        Assert.Equal("Opened a terminal.", row.Opened);
        Assert.Equal((row.Account.Name, null), Assert.Single(backend.OpenedTerminals));
    });

    [Fact]
    public void The_terminal_is_chosen_in_the_settings_and_a_missing_one_is_named() => OnWindowThread(async () =>
    {
        var (backend, model, _) = await WithTerminals();
        backend.Terminal = "wt";
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.WindowsAndUpdates);
        await Soon(window, () => page.TerminalState.IsVisible);
        Assert.Contains("Windows Terminal isn’t on this PC any more", page.TerminalState.Text);
        Assert.Equal(["Command Prompt", "PowerShell 7", "Windows Terminal (not found)"], page.TerminalChoice.Items.Cast<Choice<string>>().Select(c => c.Value));
        Assert.Equal("wt", page.TerminalChoice.SelectedValue);
        page.TerminalChoice.SelectedValue = "pwsh";
        await Soon(window, () => backend.Terminal == "pwsh" && !page.TerminalState.IsVisible);
        Assert.Equal("pwsh", page.TerminalChoice.SelectedValue);
        Assert.Equal(2, page.TerminalChoice.Items.Count);
        window.Close();
    });

    [Fact]
    public void TabIsTurnedOnAndOffWithASwitch() => OnWindowThread(async () =>
    {
        var (backend, model, _) = await WithTerminals();
        (backend.HasItself, backend.IsInPath) = (true, true);
        backend.TabIs = new([new("PowerShell 7", false, null), new("Windows PowerShell 5.1", false, "it isn’t allowed to run scripts")], true);
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.WindowsAndUpdates);
        await page.LookForOmniGraftAsync();
        Assert.Equal((false, true), (page.TabSwitch.IsChecked, page.TabSwitch.IsEnabled));
        Assert.Contains("Not in Windows PowerShell 5.1: it isn’t allowed to run scripts.", page.TabLine.Note);
        await page.ChangeTabAsync(true);
        Assert.Equal((true, true, true), (page.TabSwitch.IsChecked, page.TabSwitch.IsEnabled, backend.TabIs.IsOn));
        Assert.StartsWith("Done. Open a new terminal", page.TabState.Text);
        backend.TabProblem = new GraftException("The profile is signed.");
        await page.ChangeTabAsync(false);
        Assert.Equal((true, "The profile is signed."), (page.TabSwitch.IsChecked, page.TabState.Text));
        backend.TabProblem = null;
        await page.ChangeTabAsync(false);
        Assert.False(page.TabSwitch.IsChecked);
        // PowerShell 7 came later, and the other one may no longer run scripts.
        backend.TabIs = new([new("PowerShell 7", false, null), new("Windows PowerShell 5.1", true, "it isn’t allowed to run scripts")], true);
        await page.LookForOmniGraftAsync();
        Assert.Equal((true, true), (page.TabSwitch.IsChecked, page.TabSwitch.IsEnabled));
        Assert.Contains("Not in PowerShell 7 yet: turn this off and on again.", page.TabLine.Note);
        Assert.Contains("The line is there for Windows PowerShell 5.1, but it isn’t allowed to run scripts.", page.TabLine.Note);
        // A copy on trial has a folder of its own, and one on a guarded PC no PowerShell that reads a profile.
        foreach (var look in new TabLook[] { new([], false), new([new("Windows PowerShell 5.1", false, "it isn’t allowed to run scripts")], true) })
        {
            backend.TabIs = look;
            await page.LookForOmniGraftAsync();
            Assert.Equal((false, false, true), (page.TabSwitch.IsChecked, page.TabSwitch.IsEnabled, page.TabButton.IsVisible));
        }
        window.Close();
    });

    [Fact]
    public void The_line_for_Tab_is_copied_and_says_when_terminals_dont_find_omnigraft() => OnWindowThread(async () =>
    {
        var (backend, model, _) = await WithTerminals();
        (backend.HasItself, backend.IsInPath) = (true, true);
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        page.Choose(page.WindowsAndUpdates);
        await page.LookForOmniGraftAsync();
        Assert.Equal("", page.TabState.Text);
        var copied = "";
        page.CopyText = text => copied = text;
        page.TabButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Equal(TabCompletion.Line(TabCompletion.PowerShell), copied);
        Assert.StartsWith("Copied.", page.TabState.Text);
        foreach (var part in new[] { "omnigraft completion powershell", TabCompletion.OpenProfile, TabCompletion.AllowScripts, TabCompletion.UndoAllowScripts, "PowerShell 7 needs nothing" }) Assert.Contains(part, page.TabSteps.Text);
        Assert.True(page.TabState.IsVisible);
        page.CopyText = _ => throw new System.Runtime.InteropServices.ExternalException();
        page.TabButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.StartsWith("Another program", page.TabState.Text);
        Assert.False(page.TabSteps.IsVisible);

        backend.IsInPath = false;
        await page.LookForOmniGraftAsync();
        Assert.StartsWith("Terminals don’t find omnigraft yet", page.TabState.Text);
        Assert.True(page.TabState.IsVisible);
        page.CopyText = _ => { };
        page.TabButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Matches("^Copied\\..*\nTerminals don’t find omnigraft yet", page.TabState.Text);
        Assert.DoesNotContain("omnigraft completion", page.TabSteps.Text);
        Assert.Contains(TabCompletion.AllowScripts, page.TabSteps.Text);
        // Another one comes first in the PATH. It may know nothing of this.
        (backend.IsInPath, backend.ItselfElsewhere) = (true, @"C:\made up\other\omnigraft.exe");
        await page.LookForOmniGraftAsync();
        Assert.StartsWith(@"Terminals find another omnigraft: C:\made up\other\omnigraft.exe.", page.TabState.Text);
        page.TabButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.Contains("Terminals find another omnigraft", page.TabState.Text);
        Assert.DoesNotContain("omnigraft completion", page.TabSteps.Text);
        // Without our word it is the one that was installed.
        backend.HasItself = false;
        await page.LookForOmniGraftAsync();
        Assert.False(page.TabState.IsVisible);
        (backend.HasItself, backend.ItselfElsewhere) = (true, null);
        // Also when the button is quicker than the look at what terminals find.
        backend.IsInPath = true;
        await page.LookForOmniGraftAsync();
        backend.IsInPath = false;
        var looking = page.LookForOmniGraftAsync();
        page.TabButton.RaiseEvent(new(ButtonBase.ClickEvent));
        Assert.False(looking.IsCompleted);
        await looking;
        Assert.Matches("^Copied\\..*\nTerminals don’t find omnigraft yet", page.TabState.Text);
        Assert.DoesNotContain("omnigraft completion", page.TabSteps.Text);
        foreach (var typed in new[] { "tab", "autocomplete" })
        {
            page.SearchBox.Text = typed;
            await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.Contains(page.Results.Items.Cast<FoundLine>(), l => l.Spoken.Contains("Complete omnigraft with Tab"));
        }
        window.Close();
    });
}
