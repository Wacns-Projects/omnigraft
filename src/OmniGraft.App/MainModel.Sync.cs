using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The same settings on several PCs.</summary>
internal sealed partial class MainModel
{
    public SyncModel Sync { get; }

    internal ISettingsSync SyncFiles => backend.Sync;

    private SyncModel MadeSync()
    {
        SyncModel its = new(backend.Sync, () => Settings, TakeFromElsewhere, () => Settings.AreNotOwn || Settings.IsOnlyForNow(nameof(Settings.HideNames)) ? Phrase.Of("Waits, as your settings couldn’t be read when OmniGraft started.")
            : Backup.IsAtWork ? Phrase.Of("Waits until the backup, restore or erasing is over.") : "", () => System.Windows.Interop.ComponentDispatcher.IsThreadModal, () => HasTyped(), now, quitting.Token);
        its.Told += text =>
        {
            Say(WithWay(text));
            Remember(new PastNotice(Guid.NewGuid(), now(), NoticeKind.Settings, Phrase.Of("The same settings on several PCs"), WithWay(text)));
        };
        NamesChanged += its.Again;
        ClockChanged += its.Again;
        its.Begin();
        // It was told before OmniGraft restarted, so only the window shows it again.
        if (its.Said.Length > 0) message = WithWay(its.Said);
        return its;
    }

    private static string WithWay(string told) => told + " " + Phrase.Of("Settings, Backup and reset can put back what was here.");

    /// Whether a window has text that isn't saved yet. Set by the window.
    public Func<bool> HasTyped { get; set; } = () => false;

    /// The next start says it again, so an update needn't wait for it.
    public bool MessageSaysAgain => Sync.Said.Length > 0 && Message == WithWay(Sync.Said);
    /// The person has read what is there. Say("") only makes room.
    public void DismissMessage()
    {
        if (MessageSaysAgain) Sync.Heard();
        Say("");
    }

    /// The order of the apps or those that are hidden came from another PC.
    public event Action? AppsCame;

    /// Only choices that SyncGroups lists. They are saved together before they count, and when that fails, all stays as it was.
    private bool TakeFromElsewhere(Settings from, IReadOnlyList<string> properties)
    {
        var shown = Settings.HiddenApps.ToList();
        var its = SettingsBackup.All.Where(k => properties.Contains(k.Property) && SyncGroups.Has(k.Property)).Select(k => (k.Its, Was: k.Its.GetValue(Settings))).ToList();
        foreach (var (property, _) in its) property.SetValue(Settings, property.GetValue(from));
        if (!TrySave())
        {
            foreach (var (property, was) in its) property.SetValue(Settings, was);
            return false;
        }
        Forget();
        TextSize.Zoom = Settings.Zoom / 100.0;
        if (properties.Contains(nameof(Settings.WindowBack))) (pictureTurn, pictureState) = (pictureTurn + 1, "");
        if (Settings.MuteSounds) Sound.Stop();
        OrderGroups();
        WriteAnew(TakeLook);
        Keys.Again();
        if (properties.Any(p => p is nameof(Settings.AppOrder) or nameof(Settings.HiddenApps))) AppsCame?.Invoke();
        if (properties.Any(p => p is nameof(Settings.Theme) or nameof(Settings.Scheme) or nameof(Settings.OwnPage) or nameof(Settings.OwnAccent) or nameof(Settings.Accent) or nameof(Settings.ClearColours) or nameof(Settings.WindowBack))) ThemeChanged?.Invoke();
        if (shown.Except(Settings.HiddenApps).Any()) _ = RefreshDueAsync();
        return true;
    }
}
