using System.Diagnostics;
using System.Text.Json;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What the omnigraft command asks the window for while it runs: to change a setting, as only one of the two may write the file, and to install an update, as that replaces the command itself.
internal sealed partial class MainModel
{
    /// <param name="onWindow">Runs something on the thread of the window.</param>
    public void ListenToCommand(string root, Func<Func<Task<AppAnswer>>, Task<AppAnswer>> onWindow) =>
        _ = Task.Run(() => RunningApp.ListenAsync(root, ask => onWindow(() => AnswerCommandAsync(ask)), quitting.Token));

    /// Nothing in there is trusted more than what a person types.
    internal async Task<AppAnswer> AnswerCommandAsync(AppAsk ask)
    {
        try
        {
            return ask.Do switch
            {
                AppAsk.Set when SettingTable.Find(ask.Name) is { } its && its.Find(ask.Value) is { } value => SetForCommand(its, value),
                AppAsk.Update when System.Version.TryParse(ask.Value, out _) => await InstallForCommandAsync(ask.Value, ask.Callers),
                _ => new(false, "The open OmniGraft is another version and doesn't know this. Quit it, open it again and try once more."),
            };
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return No(InEnglish(e, "That didn't work.")); }
    }

    /// What went wrong is worded in the language of the window. The command stays English, and says less then.
    private static string InEnglish(Exception e, string fallback) =>
        Problem.Describe(e, fallback) is var said && Phrase.Book is null ? HiddenNames.Said(said, fallback) : fallback;

    private AppAnswer SetForCommand(Setting its, SettingValue value)
    {
        // What was read at the start isn't the person's own then, and a check against it would say nothing.
        if (Settings.AreNotOwn) return new(false, "The open OmniGraft couldn't read your settings when it started, so nothing was changed. Quit it, open it again and try once more.");
        if (Backup.IsErasing) return new(false, "OmniGraft is erasing its data, so nothing was changed.");
        if (its.Refusal(Settings.ToJson(), value) is { } why) return new(false, why);
        Set(its, value);
        // The setters tell of a problem in the window only.
        return TrySave() ? new(true, "") : new(false, "The open OmniGraft uses it now, but couldn't save it. It tries again when something else is changed.");
    }

    /// The same way as in the window, so that all that goes with a choice happens too.
    private void Set(Setting its, SettingValue value)
    {
        var on = value.Word == "on";
        switch (its.Property)
        {
            // While nobody knew what was chosen, they were hidden, which wasn't a choice yet.
            case nameof(Settings.HideNames): if (on != Settings.HideNames) Hide(Settings.HideEmails, on); else Settings.HideNames = on; break;
            case nameof(Settings.HideEmails): if (on != Settings.HideEmails) Hide(on, Settings.HideNames); else Settings.HideEmails = on; break;
            case nameof(Settings.AwakeForAgents): Awake.Choice = on ? Awake.WhileWorking : Awake.No; break;
            case nameof(Settings.HideTrayIcon): ShowsTrayIcon = !on; break;
            case nameof(Settings.Offline): StaysOffline = on; break;
            case nameof(Settings.CheckForUpdates): ChecksForUpdates = on; break;
            case nameof(Settings.UpdatesEvery): LooksForUpdates = int.Parse(value.Json, System.Globalization.CultureInfo.InvariantCulture); break;
            case nameof(Settings.DownloadUpdates): DownloadsUpdates = on; break;
            case nameof(Settings.InstallUpdates): InstallsUpdates = on; break;
            case nameof(Settings.TestVersions): GetsTestVersions = on; break;
            case nameof(Settings.NoGraphicsCard): UsesGraphicsCard = !on; break;
            case nameof(Settings.BackUpDaily): BacksUpDaily = on; break;
            case nameof(Settings.MuteSounds): Sound.IsMuted = on; break;
            case nameof(Settings.KeepOldChats): OldChats.IsOn = on; break;
            default:
                var property = typeof(MainModel).GetProperty(its.Property)!;
                property.SetValue(this, value.Node.Deserialize(property.PropertyType));
                break;
        }
    }

    /// How long the command that asked has to end.
    internal static TimeSpan ForCallers { get; set; } = TimeSpan.FromSeconds(30);

    private static AppAnswer No(string why) => new(false, why);

    private async Task<AppAnswer> InstallForCommandAsync(string version, IReadOnlyList<int> callers)
    {
        if (!backend.FromSetup) return No($"This copy of OmniGraft wasn't installed, so it can't update itself. New versions are at {Releases.Project}/releases.");
        if (IsOffline) return No(Settings.Internet.Refusal!);
        if (updating || checking || IsDownloading) return No("OmniGraft is already busy with an update. Its window shows how far it is.");
        if (IsSkipped(version)) return No($"You skipped OmniGraft {version}. To install it after all, choose Offer it again in its window.");
        if (await Task.Run(() => backend.IsCommandInUseBut(callers)))
            return No("Another program of OmniGraft is running, such as a session in a terminal or the part that stays with a session of Claude Code. The update would end it. Finish there first, or install the update in OmniGraft's window.");
        if (await StillBusyAsync() is { } busy) return No(busy);
        if (newVersion != version)
        {
            try { TakeAnswer(await AskForUpdateAsync()); }
            catch (Exception e) when (Phrase.Book is not null && e is not OutOfMemoryException) { return No(InEnglish(e, "The open OmniGraft couldn't check for updates. Try again later.")); }
            UpdateStateChanged();
            if (newVersion != version) return No(newVersion is null ? $"The open OmniGraft is already {VersionNumber}, and nothing newer is out." : $"OmniGraft {newVersion} is out by now. Run it again for that one.");
        }
        _ = InstallOnceEndedAsync(version, callers);
        return new(true, $"OmniGraft now downloads {version} if that isn't done yet, closes, installs it and comes back. If something is in the way, it says so itself.");
    }

    /// The command runs from the folder that is replaced, so it has to be gone first. Nothing else is ended for it, as nobody would start that again.
    private async Task InstallOnceEndedAsync(string version, IReadOnlyList<int> callers)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < ForCallers && await Task.Run(() => callers.Any(IsRunning))) await Task.Delay(100);
        try
        {
            // A check that began meanwhile can take long, as it may download the update. UpdateAsync would do nothing then, and say nothing.
            while ((checking || IsDownloading) && !updating) await Task.Delay(100, quitting.Token);
        }
        catch (OperationCanceledException) { return; }
        // Another install says itself how it goes.
        if (updating) return;
        // The person agreed to this version only.
        if (newVersion != version || IsSkipped(version))
        {
            SayUpdate(newVersion is { } next && next != version ? Phrase.Of($"OmniGraft {version} wasn’t installed, as was asked for in a terminal: {next} is out by now.")
                : Phrase.Of($"OmniGraft {version} wasn’t installed, as was asked for in a terminal: it isn’t offered any more."), true);
            return;
        }
        await UpdateAsync(null, gently: true);
    }

    /// Whether a dialog, a question or a page in a window of its own is open, also while it is put away. Set by the running app.
    public Func<bool> HasDialog { get; set; } = () => false;
    /// A reading or the start is over in a moment.
    internal static TimeSpan ForWork { get; set; } = TimeSpan.FromSeconds(15);

    /// What a restart would take from the person, who may not see OmniGraft now. Null when there is nothing.
    private string? WhyBusy() => IsAtWork ? WorkGoesOn : HasDialog() ? DialogIsOpen : null;

    // For the command, and so never in another language. SaidBusy has what the window shows.
    private const string WorkGoesOn = "OmniGraft is in the middle of something that a restart would cut off, such as a sign-in, a dictation, a message, a backup, a web page of Kimi or keeping the PC awake. Finish that first, or install the update in its window.";
    private const string DialogIsOpen = "A dialog or another window of OmniGraft is open, which a restart would close. Close it first, or install the update in the main window.";
    private static string SaidBusy(string why) => why switch
    {
        WorkGoesOn => Phrase.Of("OmniGraft is in the middle of something that a restart would cut off, such as a sign-in, a dictation, a message, a backup, a web page of Kimi or keeping the PC awake. Finish that first, or install the update in its window."),
        DialogIsOpen => Phrase.Of("A dialog or another window of OmniGraft is open, which a restart would close. Close it first, or install the update in the main window."),
        _ => why,
    };

    private async Task<string?> StillBusyAsync()
    {
        for (var waited = Stopwatch.StartNew(); ; await Task.Delay(100))
            {
            var why = WhyBusy();
            if (why is null || waited.Elapsed >= ForWork) return why;
        }
    }

    private static bool IsRunning(int process)
    {
        try { using var its = Process.GetProcessById(process); return !its.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
        // It is there, and Windows says no more.
        catch (System.ComponentModel.Win32Exception) { return true; }
    }
}
