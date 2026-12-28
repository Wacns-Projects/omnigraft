using System.IO;
using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

/// Whether omnigraft can be typed in terminals. The installer turns it on, and here is where it can be turned off.
internal partial class SettingsPage
{
    /// Without the name of the person in it, and as Windows itself writes it.
    private static string Short(string folder) => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } home && folder.StartsWith(home, StringComparison.OrdinalIgnoreCase)
        ? "%USERPROFILE%" + folder[home.Length..] : folder;

    private void ShowWord(ShortLook look)
    {
        var isOn = look.Word.Length > 0 && look.IsFound;
        WordSwitch.IsChecked = isOn;
        WordSwitch.IsEnabled = isOn || look is { CanAdd: true, Elsewhere: null };
        WordLine.Note = look.CanAdd ? Phrase.Of($"Keeps {Short(look.Folder)} at the end of your PATH, the list of folders that terminals search. The installer turns this on.")
            // Where the command is in any case. The other folder has it only when somebody put it there.
            : Phrase.Of($"This copy of OmniGraft has a folder of its own, so it leaves your PATH alone. To type omnigraft, add this folder to your PATH yourself: {Short(Path.GetDirectoryName(model.OmniGraftProgram)!)}");
        if (look.Elsewhere is { } own && Files.Same(own, model.OmniGraftProgram)) ShowWordState(Phrase.Of("Terminals find this omnigraft."));
        else if (look.Elsewhere is { } other) ShowWordState(isOn ? Phrase.Of($"Another omnigraft comes first: {other}") : Phrase.Of($"Terminals find another omnigraft already: {other}"));
        else if (look.Problem is { } problem) ShowWordState(problem);
    }

    private void ShowNoWord(string problem) { WordSwitch.IsEnabled = false; ShowWordState(problem); }

    private void ShowWordState(string text, bool saysAgain = true)
    {
        Messages.SetSaysAgain(WordState, saysAgain);
        WordState.Text = text;
        WordState.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ChangeWord(object sender, RoutedEventArgs e) => await ChangeWordAsync(WordSwitch.IsChecked == true);

    internal async Task ChangeWordAsync(bool on)
    {
        WordSwitch.IsEnabled = false;
        // The switch says what is done and the note names the folder, so nothing more is asked.
        var problem = await model.SetItselfShortAsync(on);
        if (on && problem is null) problem = await model.AddShortsToPathAsync();
        ShowWordState("");
        await LookForOmniGraftAsync();
        ShowWordState(problem ?? (on ? Phrase.Of("Done. Open a new terminal to use it.") : Phrase.Of("Done. New terminals don’t know omnigraft any more.")), saysAgain: false);
        MainWindow.Announce(WordState);
    }
}
