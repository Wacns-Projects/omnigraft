using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What has a key of its own that the person can change. The names are saved, so they stay as they are.</summary>
internal enum KeyAction
{
    Palette, Names, Find, Refresh, CopyMessage, AddAccount,
    Accounts, Usage, Conversations, Agents, Subscriptions, Tools, Projects, Settings,
    NextPlace, PreviousPlace, PreviousMessage, NextMessage, Help,
}

/// <summary>What a page does for a key. They have no keys themselves, as WPF's own commands do, which would go on working after another one was chosen.</summary>
internal static class AppCommands
{
    public static RoutedCommand Find { get; } = new(nameof(Find), typeof(AppCommands));
    public static RoutedCommand Refresh { get; } = new(nameof(Refresh), typeof(AppCommands));
}

/// <summary>The keys that work in OmniGraft's windows: the original ones, or those that the person chose instead.</summary>
internal sealed class AppKeys(Settings settings, Action save) : Observable
{
    /// For a part that belongs to no window with keys of its own.
    public static AppKeys Originals { get; } = new(new(), () => { });

    private static readonly KeyAction[] all = Enum.GetValues<KeyAction>();

    /// Says what else has a combination in every program, such as "Ctrl+Shift+U is your shortcut key for usage.", or null.
    public Func<KeyCombination, string?> Elsewhere { get; init; } = _ => null;
    /// Set while a key is being pressed for an action. Told of one that Windows hands to OmniGraft directly, which no window sees.
    public Action<string>? Choosing { get; set; }
    /// Another one after each change, for what shows a key.
    public int Version { get; private set; }

    public void Again() { Version++; Changed(""); }

    public static string Does(KeyAction action) => action switch
    {
        KeyAction.Help => Phrase.Of("Open the help about this page"),
        KeyAction.Palette => Phrase.Of("Go somewhere or do something by typing it"),
        KeyAction.Names => Phrase.Of("Hide names and emails, or show them again"),
        KeyAction.Find => Phrase.Of("Search, on a page that has a search"),
        KeyAction.Refresh => Phrase.Of("Refresh, on a page that can be refreshed"),
        KeyAction.CopyMessage => Phrase.Of("Copy the newest message, and pressed again the next one"),
        KeyAction.AddAccount => Phrase.Of("Add an account"),
        KeyAction.Usage => Phrase.Of("Open Usage and cost"),
        KeyAction.NextPlace => Phrase.Of("Go to the next place with the words"),
        KeyAction.PreviousPlace => Phrase.Of("Go to the previous place with the words"),
        KeyAction.PreviousMessage => Phrase.Of("Go to the previous message of yours"),
        KeyAction.NextMessage => Phrase.Of("Go to the next message of yours"),
        _ => Phrase.Of($"Open {MenuPages.Label(Enum.Parse<Place>(action.ToString()))}"),
    };

    /// Those that do something now, in the order of the list.
    public IEnumerable<KeyAction> There => all.Where(IsThere);
    /// As they stand in the menu, and then those that are hidden from it.
    public IEnumerable<KeyAction> Pages => MenuPages.InMenu(settings).Concat(MenuPages.LeftOut(settings)).Select(MenuPages.KeyOf);
    /// The number that opens the page, whichever is there. 0 for one that isn't in the menu, or is no page.
    private int NumberOf(KeyAction action) => MenuPages.InMenu(settings).Select(MenuPages.KeyOf).ToList().IndexOf(action) + 1;
    public static bool IsPage(KeyAction action) => Enum.TryParse<Place>(action.ToString(), out _);
    public bool IsHiddenPage(KeyAction action) => IsPage(action) && NumberOf(action) == 0;
    private bool IsThere(KeyAction action) => settings.ShowConversations
        || action is not (KeyAction.Conversations or KeyAction.Agents or KeyAction.NextPlace or KeyAction.PreviousPlace or KeyAction.PreviousMessage or KeyAction.NextMessage);

    /// The pages are counted from the top of the menu. Null for one that is hidden from it, so that a number always opens what the menu shows there.
    public KeyCombination? Original(KeyAction action) => KeyCombination.Read(action switch
    {
        KeyAction.Palette => "Ctrl+K", KeyAction.Names => KeyList.Names, KeyAction.Find => "Ctrl+F", KeyAction.Refresh => "F5", KeyAction.CopyMessage => "Ctrl+Shift+C", KeyAction.AddAccount => "Ctrl+N",
        KeyAction.NextPlace => "F3", KeyAction.PreviousPlace => "Shift+F3", KeyAction.PreviousMessage => "Ctrl+Up", KeyAction.NextMessage => "Ctrl+Down", KeyAction.Help => "F1",
        _ => NumberOf(action) is > 0 and var number ? $"Ctrl+{number}" : "",
    });

    public bool IsChanged(KeyAction action) => settings.Keys.ContainsKey(action.ToString());
    public bool AnyChanged => all.Any(IsChanged);

    /// Null when it was taken away.
    private KeyCombination? Wanted(KeyAction action) => settings.Keys.TryGetValue(action.ToString(), out var chosen) ? KeyCombination.Read(chosen) : Original(action);

    /// The key of each action. One that was chosen goes before one that is only the original of something else, which can come later: with another page in the menu, or with a new version.
    private Dictionary<KeyAction, KeyCombination> InUse()
    {
        var (found, taken) = (new Dictionary<KeyAction, KeyCombination>(), new HashSet<KeyCombination>());
        foreach (var action in There.OrderByDescending(IsChanged))
            if (Wanted(action) is { } key && Elsewhere(key) is null && taken.Add(key)) found[action] = key;
        return found;
    }

    public KeyCombination? Now(KeyAction action) => InUse().GetValueOrDefault(action);
    /// In words, or "" for none.
    public string Text(KeyAction action) => Now(action)?.Shown ?? "";
    public KeyAction? Holder(KeyCombination key) => InUse().Where(k => k.Value == key).Select(k => (KeyAction?)k.Key).FirstOrDefault();
    private static string Holds(KeyCombination key, KeyAction holder) => Phrase.Of($"{key.Shown} already does this in OmniGraft: {Does(holder)}.");
    /// What has it here, as a sentence, or null.
    public string? WhoHas(KeyCombination key) => Holder(key) is { } holder ? Holds(key, holder) : null;

    /// Why an action has no key although nobody took it away, or "".
    public string WhyNone(KeyAction action) => Wanted(action) is { } key && Now(action) is null ? Elsewhere(key) ?? WhoHas(key) ?? "" : "";

    public static KeyCombination Of(KeyEventArgs e) => Of(KeyList.Of(e), Keyboard.Modifiers);
    public static KeyCombination Of(Key key, ModifierKeys held) =>
        new(held.HasFlag(ModifierKeys.Control), held.HasFlag(ModifierKeys.Alt), held.HasFlag(ModifierKeys.Shift), KeyInterop.VirtualKeyFromKey(key));

    /// The action of the key that was pressed.
    public KeyAction? Pressed(KeyEventArgs e) => Keyboard.Modifiers.HasFlag(ModifierKeys.Windows) ? null : Holder(Of(e));

    /// Why nobody can choose it, or null. Only what is known to be free is allowed.
    public static string? Reserved(KeyCombination key)
    {
        const int f1 = 0x70, f4 = 0x73, f10 = 0x79, f24 = 0x87;
        var (isF, isLetter) = (key.Key is >= f1 and <= f24, key.Key is >= 'A' and <= 'Z');
        if (ZoomKeys.IsFixed(key)) return Phrase.Of("Ctrl with plus, minus or 0 is for the zoom.");
        if (key.Alt) return Phrase.Of("Alt presses buttons, and together with Ctrl it types signs on many keyboards. Use Ctrl, with or without Shift.");
        if (!isF && !isLetter && key.Key is not (>= '0' and <= '9')) return Phrase.Of("This key always moves, writes or presses something. Use a letter, a digit or an F key.");
        if (!isF && !key.Ctrl) return Phrase.Of("Hold Ctrl with it, as this key types something by itself.");
        if (key.Key is f1 or f4 or f10) return Phrase.Of($"{key.Shown} keeps the use it has in every program.");
        return isLetter && "ACVXYZ".Contains((char)key.Key) ? Phrase.Of($"{key.Shown} is for editing text.") : null;
    }

    /// Says what is wrong, and changes nothing then.
    public string? Choose(KeyAction action, KeyCombination key)
    {
        if (key == Now(action)) return null;
        var isOriginal = key == Original(action);
        if ((Elsewhere(key) ?? WhoHas(key)) is { } taken) return taken;
        if ((isOriginal ? null : Reserved(key)) is { } reserved) return reserved;
        if (isOriginal) settings.Keys.Remove(action.ToString()); else settings.Keys[action.ToString()] = key.ToString();
        Saved();
        return null;
    }

    public string? GoBack(KeyAction action)
    {
        if (Original(action) is { } original && Choose(action, original) is { } taken) return taken;
        // Chosen by hand before it became the original.
        if (settings.Keys.Remove(action.ToString())) Saved();
        return null;
    }

    /// What becomes of what has a key when it is given up, as a sentence.
    public string AfterGivingUp(KeyCombination key) => Holder(key) is not { } holder ? ""
        : Original(holder) is not { } original ? Phrase.Of("That page then has no key, as it is hidden from the menu.")
        : original != key && (Elsewhere(original) ?? WhoHas(original)) is not null ? Phrase.Of($"That then has no key, as something else has {original.Shown}.")
        : Phrase.Of("That then goes back to its original key.");

    /// Something else gets the key. What had it goes back to its original one, or has none if that is taken.
    public void GiveUp(KeyCombination key) { if (Holder(key) is { } action && GoBack(action) is not null) TakeAway(action); }

    public void TakeAway(KeyAction action) { settings.Keys[action.ToString()] = ""; Saved(); }
    public void GoBackForAll() { foreach (var action in all) settings.Keys.Remove(action.ToString()); Saved(); }

    private void Saved() { save(); Again(); }

    /// Without what can't be read. An action of a newer version stays.
    public static Dictionary<string, string> Checked(Dictionary<string, string>? saved) =>
        (saved ?? []).Where(k => k.Value is "" || KeyCombination.Read(k.Value) is { } key && Reserved(key) is null).ToDictionary(k => k.Key, k => k.Value);
}
