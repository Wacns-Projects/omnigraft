using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

/// Whether Claude may update itself. That is a setting of Windows that only an administrator can change, so it is a button with a question and no switch.
internal partial class SettingsPage
{
    private ClaudeStopState? claudeStop;
    /// Asks before anything is changed. Tests answer themselves.
    internal Func<string, bool>? ConfirmClaudeStop { get; set; }

    internal async Task LookAtClaudeStopAsync(string? answer = null, string? quietAnswer = null)
    {
        var problem = "";
        try { claudeStop = await model.ClaudeStopAsync(); }
        catch (GraftException e) { (claudeStop, problem) = (ClaudeStopState.Managed, e.Message); }
        var isOurs = claudeStop is ClaudeStopState.Stopped or ClaudeStopState.Overruled;
        ClaudeStopButton.Content = Phrase.Of(isOurs ? "Let it update again…" : "Stop its updates…");
        ClaudeStopButton.IsEnabled = isOurs || claudeStop == ClaudeStopState.Updates;
        var state = problem.Length > 0 ? problem : claudeStop switch
        {
            null => Phrase.Of("This copy of OmniGraft has a folder of its own, so it leaves the settings of Claude alone."),
            ClaudeStopState.Stopped when model.UpdateClaudeQuietly => Phrase.Of("Claude is told not to update by itself. OmniGraft does it instead."),
            ClaudeStopState.Stopped => Phrase.Of("Claude is told not to update by itself. To update it, choose “Look for a newer version” under Claude on the Accounts page."),
            ClaudeStopState.Overruled => Phrase.Of("Set here, but this PC has settings of its own for Claude, and those count instead."),
            ClaudeStopState.Managed => Phrase.Of("Your organisation or another program has settings for Claude on this PC, so OmniGraft changes nothing there."),
            _ => "",
        };
        ClaudeStopText.Text = string.Join(" ", new[] { answer, state }.Where(t => !string.IsNullOrEmpty(t)));
        ClaudeStopText.Visibility = ClaudeStopText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        await ShowClaudeQuietAsync(quietAnswer);
    }

    private async Task ShowClaudeQuietAsync(string? answer)
    {
        var fits = await model.CanUpdateClaudeQuietlyAsync();
        var isOn = model.UpdateClaudeQuietly;
        ClaudeQuietSwitch.IsChecked = isOn;
        // What is on can always be turned off.
        ClaudeQuietSwitch.IsEnabled = isOn || fits && claudeStop is ClaudeStopState.Updates or ClaudeStopState.Stopped;
        ClaudeQuietText.Text = answer ?? (claudeStop is null ? "" : !fits ? Phrase.Of("Not for this kind of Claude install. It is updated in a terminal that you see.")
            : isOn && claudeStop != ClaudeStopState.Stopped ? Phrase.Of("This waits, because Claude’s own updates aren’t stopped here.") : "");
        ClaudeQuietText.Visibility = ClaudeQuietText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ChangeClaudeQuiet(object sender, RoutedEventArgs e) => await ChangeClaudeQuietAsync(ClaudeQuietSwitch.IsChecked == true);

    /// Claude would update itself in the middle of work, so its own updates are stopped first, after the same question and with the same yes to Windows.
    internal async Task ChangeClaudeQuietAsync(bool on)
    {
        string? answer = null;
        if (on && claudeStop == ClaudeStopState.Updates)
        {
            var question = ClaudeStopQuestion(true, byOmniGraft: true);
            if (!(ConfirmClaudeStop?.Invoke(question) ?? QuestionBox.Asks(Host, question))) { ClaudeQuietSwitch.IsChecked = false; return; }
            ClaudeQuietSwitch.IsEnabled = false;
            try { if (!await model.SetClaudeStopAsync(true)) (on, answer) = (false, Phrase.Of("Nothing was changed, as Windows didn’t get its yes.")); else answer = FromNextStart; }
            catch (Exception problem) when (problem is not OutOfMemoryException) { (on, answer) = (false, Problem.Describe(problem, Phrase.Of("It couldn’t be changed."))); }
        }
        model.UpdateClaudeQuietly = on;
        await LookAtClaudeStopAsync(quietAnswer: answer);
        if (ClaudeQuietText.Text.Length > 0) MainWindow.Announce(ClaudeQuietText);
    }

    /// Claude reads the setting only when it starts.
    private static string FromNextStart => Phrase.Of("Done. A Claude that is open now follows it once you have closed and opened it again.");

    internal static string ClaudeStopQuestion(bool stops, bool byOmniGraft = false) => stops
        ? $"{Phrase.Of("Stop Claude from updating itself?")}\n\n{(byOmniGraft ? Phrase.Of("OmniGraft updates it instead, once nothing of Claude is at work in any account. It does so only while OmniGraft is running, and security fixes can come later.") : Phrase.Of("Security fixes come with updates. While they are stopped, you get them only when you let Claude update again."))}\n\n"
            + $"{Phrase.Of("OmniGraft adds one value to your settings in Windows, the one that Anthropic has for organisations:")}\n{Place}\n{ClaudeStop.Value} = 1\n\n"
            + $"{Phrase.Of("It counts for all your accounts of Claude for Windows. While it is there, Claude can also hide its choice of early versions and say that your organisation manages it.")}\n\n"
            + Phrase.Of("Windows asks for an administrator now. You can take it back here at any time, in the same way.")
        : $"{Phrase.Of("Let Claude update itself again?")}\n\n{Phrase.Of("OmniGraft takes away the value it added to your settings in Windows, and nothing else:")}\n{Place}\n{ClaudeStop.Value}\n\n{Phrase.Of("Windows asks for an administrator now.")}";
    private const string Place = @"HKEY_CURRENT_USER\Software\Policies\Claude";

    private async void ChangeClaudeStop(object sender, RoutedEventArgs e) => await ChangeClaudeStopAsync();

    internal async Task ChangeClaudeStopAsync()
    {
        var stops = claudeStop == ClaudeStopState.Updates;
        var question = ClaudeStopQuestion(stops);
        if (!(ConfirmClaudeStop?.Invoke(question) ?? QuestionBox.Asks(Host, question))) return;
        ClaudeStopButton.IsEnabled = false;
        string answer;
        try
        {
            answer = !await model.SetClaudeStopAsync(stops) ? Phrase.Of("Nothing was changed, as Windows didn’t get its yes.")
                : stops ? FromNextStart : Phrase.Of("Done. Claude may update itself again.");
        }
        catch (Exception problem) when (problem is not OutOfMemoryException) { answer = Problem.Describe(problem, Phrase.Of("It couldn’t be changed.")); }
        // The two belong together: with its own updates on, Claude waits for nobody.
        if (!stops && await model.ClaudeStopAsync() == ClaudeStopState.Updates) model.UpdateClaudeQuietly = false;
        await LookAtClaudeStopAsync(answer);
        MainWindow.Announce(ClaudeStopText);
    }
}
