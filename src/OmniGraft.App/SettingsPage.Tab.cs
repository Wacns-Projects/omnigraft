using System.Runtime.InteropServices;
using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

/// Whether Tab completes omnigraft in PowerShell. The installer turns it on, and here is where it can be turned off. The line can also be copied, for a profile that OmniGraft leaves alone.
internal partial class SettingsPage
{
    /// Replaced by tests, which must leave the clipboard alone.
    internal Action<string> CopyText { get; set; } = Clipboard.SetText;
    /// What is known about omnigraft in terminals, or "" when nothing is in the way.
    private string copied = "", inTheWay = "";
    private bool hasCopied;

    /// Without the word omnigraft in terminals there is nothing to complete.
    internal async Task LookForOmniGraftAsync()
    {
        (copied, hasCopied) = ("", false);
        await ShowTabAsync();
        try
        {
            var look = await model.ItselfShortAsync();
            ShowWord(look);
            inTheWay = look switch
            {
                // Somebody put it there without us, as an installer does.
                { Word: "", Elsewhere: not null } or { Word.Length: > 0, Elsewhere: null, IsFound: true } => "",
                { Elsewhere: { } other } => $"Terminals find another omnigraft: {other}. Tab asks that one, so it may offer something else or nothing. Take it out of your PATH if you don’t need it.",
                { CanAdd: true } => "Terminals don’t find omnigraft yet. Turn on “Type omnigraft in every terminal” first.",
                _ => "Terminals don’t find omnigraft.",
            };
        }
        // Where the word is added says what is wrong.
        catch (Exception e) { inTheWay = ""; ShowNoWord(Problem.Describe(e, "Whether terminals find omnigraft couldn’t be read.")); }
        ShowTabState();
    }

    private async Task ShowTabAsync()
    {
        try
        {
            var look = await model.TabAsync();
            var can = look.CanSet && look.Shells.Any(s => s.HasLine || s.Problem is null);
            (TabSwitch.IsChecked, TabSwitch.IsEnabled) = (look.IsOn, can);
            var usable = look.Shells.Where(s => s.Problem is null && (s.HasLine || !look.IsOn)).Select(s => s.Name).ToList();
            TabLine.Note = $"Tab then fills in commands, options and names of accounts{(usable.Count > 0 ? $" in {string.Join(" and ", usable)}" : " in PowerShell")}. "
                + (look is { CanSet: true, Shells.Count: 0 } ? "Windows names no Documents folder, where PowerShell keeps your profile." : look.CanSet ? "This keeps one line in your profile, the file PowerShell reads when it starts. The installer turns it on." : "This copy of OmniGraft has a folder of its own, so it leaves your profile alone.")
                + string.Concat(look.Shells.Select(s => s switch
                {
                    { HasLine: true, Problem: { } problem } => $"\nThe line is there for {s.Name}, but {problem}.",
                    { Problem: { } problem } => $"\nNot in {s.Name}: {problem}.",
                    { HasLine: false } when look.IsOn => $"\nNot in {s.Name} yet: turn this off and on again.",
                    _ => "",
                }));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            TabSwitch.IsEnabled = false;
            TabLine.Note = Problem.Describe(e, "Your PowerShell profile couldn’t be read.");
        }
    }

    private async void ChangeTab(object sender, RoutedEventArgs e) => await ChangeTabAsync(TabSwitch.IsChecked == true);

    internal async Task ChangeTabAsync(bool on)
    {
        TabSwitch.IsEnabled = false;
        var problem = await model.SetTabAsync(on);
        await ShowTabAsync();
        (copied, hasCopied) = (problem ?? (on ? "Done. Open a new terminal to use it." : "Done. New terminals don’t complete omnigraft any more."), false);
        ShowTabState();
        MainWindow.Announce(TabState);
    }

    private void ShowTabState()
    {
        // The rest is found again.
        Messages.SetSaysAgain(TabState, copied.Length == 0);
        TabState.Text = string.Join("\n", new[] { copied, inTheWay }.Where(t => t.Length > 0));
        // Not said aloud with the line above, as nobody could follow commands that way.
        TabSteps.Text = !hasCopied ? "" : $"""
            1. In PowerShell, type:
            {TabCompletion.OpenProfile}
            2. If Notepad asks whether to make the file, choose Yes. Paste the line at the end, save, and open a new terminal.

            PowerShell 7 needs nothing else. Windows PowerShell 5.1 reads a profile only when scripts are allowed, and until then shows an error in each new window. Allowing them is your choice, and OmniGraft never does it. This lets you run scripts made on this PC, and downloaded ones only when they are signed:
            {TabCompletion.AllowScripts}
            To undo that:
            {TabCompletion.UndoAllowScripts}
            """.ReplaceLineEndings("\n")
            // Only our own can say so, and only where terminals find it. Whether they do can turn out after the click.
            + (inTheWay.Length == 0 ? "\n\nTo copy these steps from a terminal, type omnigraft completion powershell. For Git Bash, type omnigraft completion bash." : "");
        foreach (var text in new[] { TabState, TabSteps }) text.Visibility = text.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyTabLine(object sender, RoutedEventArgs e)
    {
        try
        {
            CopyText(TabCompletion.Line(TabCompletion.PowerShell));
            (copied, hasCopied) = ("Copied. Now put it into your profile, with the steps below.", true);
        }
        catch (ExternalException) { (copied, hasCopied) = ("Another program is using the clipboard. Try again.", false); }
        ShowTabState();
        UpdateLayout();
        ((FrameworkElement)TabState.Parent).BringIntoView();
        MainWindow.Announce(TabState);
    }
}
