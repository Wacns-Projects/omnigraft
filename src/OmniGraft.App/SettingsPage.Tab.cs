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
                { Elsewhere: { } other } => Phrase.Of($"Terminals find another omnigraft: {other}. Tab asks that one, so it may offer something else or nothing. Take it out of your PATH if you don’t need it."),
                { CanAdd: true } => Phrase.Of("Terminals don’t find omnigraft yet. Turn on “Type omnigraft in every terminal” first."),
                _ => Phrase.Of("Terminals don’t find omnigraft."),
            };
        }
        // Where the word is added says what is wrong.
        catch (Exception e) { inTheWay = ""; ShowNoWord(Problem.Describe(e, Phrase.Of("Whether terminals find omnigraft couldn’t be read."))); }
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
            var what = usable switch
            {
                [] => Phrase.Of("Tab then fills in commands, options and names of accounts in PowerShell."),
                [var one] => Phrase.Of($"Tab then fills in commands, options and names of accounts in {one}."),
                [var one, var other, ..] => Phrase.Of($"Tab then fills in commands, options and names of accounts in {one} and {other}."),
            };
            TabLine.Note = what + " " + Phrase.Of(look is { CanSet: true, Shells.Count: 0 } ? "Windows names no Documents folder, where PowerShell keeps your profile." : look.CanSet ? "This keeps one line in your profile, the file PowerShell reads when it starts. The installer turns it on." : "This copy of OmniGraft has a folder of its own, so it leaves your profile alone.")
                + string.Concat(look.Shells.Select(s => s switch
                {
                    { HasLine: true, Problem: { } problem } => "\n" + Phrase.Of($"The line is there for {s.Name}, but {problem}."),
                    { Problem: { } problem } => "\n" + Phrase.Of($"Not in {s.Name}: {problem}."),
                    { HasLine: false } when look.IsOn => "\n" + Phrase.Of($"Not in {s.Name} yet: turn this off and on again."),
                    _ => "",
                }));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            TabSwitch.IsEnabled = false;
            TabLine.Note = Problem.Describe(e, Phrase.Of("Your PowerShell profile couldn’t be read."));
        }
    }

    private async void ChangeTab(object sender, RoutedEventArgs e) => await ChangeTabAsync(TabSwitch.IsChecked == true);

    internal async Task ChangeTabAsync(bool on)
    {
        TabSwitch.IsEnabled = false;
        var problem = await model.SetTabAsync(on);
        await ShowTabAsync();
        (copied, hasCopied) = (problem ?? (on ? Phrase.Of("Done. Open a new terminal to use it.") : Phrase.Of("Done. New terminals don’t complete omnigraft any more.")), false);
        ShowTabState();
        MainWindow.Announce(TabState);
    }

    private void ShowTabState()
    {
        // The rest is found again.
        Messages.SetSaysAgain(TabState, copied.Length == 0);
        TabState.Text = string.Join("\n", new[] { copied, inTheWay }.Where(t => t.Length > 0));
        // Not said aloud with the line above, as nobody could follow commands that way.
        TabSteps.Text = !hasCopied ? "" : string.Join("\n",
            Phrase.Of("1. In PowerShell, type:"),
            Phrase.Apart(TabCompletion.OpenProfile),
            Phrase.Of("2. If Notepad asks whether to make the file, choose Yes. Paste the line at the end, save, and open a new terminal."),
            "",
            Phrase.Of("PowerShell 7 needs nothing else. Windows PowerShell 5.1 reads a profile only when scripts are allowed, and until then shows an error in each new window. Allowing them is your choice, and OmniGraft never does it. This lets you run scripts made on this PC, and downloaded ones only when they are signed:"),
            Phrase.Apart(TabCompletion.AllowScripts),
            Phrase.Of("To undo that:"),
            Phrase.Apart(TabCompletion.UndoAllowScripts))
            // Only our own can say so, and only where terminals find it. Whether they do can turn out after the click.
            + (inTheWay.Length == 0 ? "\n\n" + Phrase.Of("To copy these steps from a terminal, type omnigraft completion powershell. For Git Bash, type omnigraft completion bash.") : "");
        foreach (var text in new[] { TabState, TabSteps }) text.Visibility = text.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyTabLine(object sender, RoutedEventArgs e)
    {
        try
        {
            CopyText(TabCompletion.Line(TabCompletion.PowerShell));
            (copied, hasCopied) = (Phrase.Of("Copied. Now put it into your profile, with the steps below."), true);
        }
        catch (ExternalException) { (copied, hasCopied) = (Phrase.Of("Another program is using the clipboard. Try again."), false); }
        ShowTabState();
        UpdateLayout();
        ((FrameworkElement)TabState.Parent).BringIntoView();
        MainWindow.Announce(TabState);
    }
}
