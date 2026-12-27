using System.Runtime.InteropServices;
using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The line that lets Tab complete omnigraft. The person puts it into their profile, as OmniGraft changes no profile.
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

    private void ShowTabState()
    {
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
