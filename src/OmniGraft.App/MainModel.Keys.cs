using OmniGraft.Core;

namespace OmniGraft.App;

/// The keys: those of the windows, and those that work in every program.
internal sealed partial class MainModel
{
    public AppKeys Keys { get; private set; } = null!;
    public OpenKey OpenKey { get; private set; } = null!;

    /// Above other windows, and without a button in the taskbar.
    public bool WindowOnTop { get => Settings.WindowOnTop; set => Choose(() => Settings.WindowOnTop = value); }
    public bool OutOfTaskbar { get => Settings.OutOfTaskbar; set => Choose(() => Settings.OutOfTaskbar = value); }

    public string PaletteNote => Keys.Text(KeyAction.Palette) is { Length: > 0 } key ? Phrase.Of($"See every key and choose others. {key} finds every page, setting, account and action by typing.") : Phrase.Of("See every key and choose others");
    public string NamesNote => NamesNoteWith(ShowsTrayIcon && TrayMenu.Has(Settings, TrayItem.Names));
    private string NamesNoteWith(bool inMenu) => Phrase.Of("For sharing your screen: with names hidden, accounts have names such as “Claude 2”, and tags and notes are left out.") + " "
        + ((Keys.Text(KeyAction.Names), inMenu) switch
        {
            ({ Length: > 0 } key, true) => Phrase.Of($"{key} in this window, or the menu of the icon by the clock, hides names and goes back to what you had.") + " ",
            ({ Length: > 0 } key, _) => Phrase.Of($"{key} in this window hides names and goes back to what you had.") + " ",
            (_, true) => Phrase.Of("The menu of the icon by the clock hides names and goes back to what you had.") + " ",
            _ => "",
        })
        + Phrase.Of("What a conversation says and what an agent asks stay readable. So do files you save, omnigraft on the command line, and the apps’ own windows, shortcuts and taskbar buttons.");

    /// The key isn't torn apart at the end of a line.
    public string CopyNote => Keys.Text(KeyAction.CopyMessage) is { Length: > 0 } key
        ? Phrase.Of($"Messages and errors can be copied. Right-click one, or press {key.Replace("+", "\u2060+\u2060")} for the newest one and again for the next.") : Phrase.Of("Messages and errors can be copied. Right-click one.");

    private void StartKeys()
    {
        Keys = new(Settings, SaveSettings) { Elsewhere = key => Whose(key, null) };
        Keys.PropertyChanged += (_, _) => { Changed(nameof(PaletteNote)); Changed(nameof(NamesNote)); Changed(nameof(CopyNote)); Changed(nameof(PagesNote)); Changed(nameof(ZoomNote)); };
        OpenKey = new(Settings, SaveSettings);
        foreach (var its in new AnywhereKey[] { UsageKey, OpenKey })
        {
            its.IsUsed = key => Keys.WhoHas(key) ?? Whose(key, its);
            its.PropertyChanged += (_, _) => Keys.Again();
        }
        UsageKey.PropertyChanged += (_, _) => { Changed(nameof(CanNameOnScreen)); Changed(nameof(OnScreenNote)); };
        Dictation.UsedFor = name => KeyCombination.Read(name) is { } key ? Keys.WhoHas(key) : null;
        Dictation.GiveUp = name => { if (KeyCombination.Read(name) is { } key) Keys.GiveUp(key); };
        Dictation.AfterGivingUp = name => KeyCombination.Read(name) is { } key ? Keys.AfterGivingUp(key) : "";
        // Given another key, the action leaves this one free.
        Keys.PropertyChanged += (_, _) => Dictation.LookAtKeys();
        var was = (Dictation.Works, Dictation.Key);
        Dictation.PropertyChanged += (_, _) => { if (was == (was = (Dictation.Works, Dictation.Key))) return; Keys.Again(); };
    }

    /// Which key for every program this is, other than the one that is asked for.
    private string? Whose(KeyCombination key, AnywhereKey? but)
    {
        var name = key.ToString();
        return new AnywhereKey[] { UsageKey, OpenKey }.FirstOrDefault(k => k != but && k.IsOn && k.Text == name) is { } its ? Phrase.Of($"{key} is {its.Name}.")
            : Dictation.Works && Dictation.Key == name ? Phrase.Of($"{key} is your key for dictation.") : null;
    }

    /// A key is being pressed in a box now, so it does nothing else.
    public bool IsChoosingKey => UsageKey.Choosing is not null || OpenKey.Choosing is not null || Keys.Choosing is not null;

    /// A key for every program was pressed. While one is being chosen, the box is told instead, as only OmniGraft gets this key and not its window.
    public void Pressed(AnywhereKey its, Action act)
    {
        // Pressed in its own box, it is being tried.
        if (its.Choosing is null && KeyCombination.Parse(its.Text) is { } key && (UsageKey.Take(key) || OpenKey.Take(key))) return;
        if (Keys.Choosing is { } tell) tell(Phrase.Of($"{its.Text} is {its.Name}."));
        else act();
    }

    private bool TakesDictationKey(string name)
    {
        if (UsageKey.IsDictationKey(name) || OpenKey.IsDictationKey(name)) return true;
        if (Keys.Choosing is not { } tell) return false;
        tell(Phrase.Of($"{name} is your key for dictation."));
        return true;
    }
}
