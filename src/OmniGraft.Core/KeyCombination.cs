namespace OmniGraft.Core;

/// <summary>A shortcut for the whole of Windows: two or three of Ctrl, Alt and Shift with a key. Key is Windows' number for it.</summary>
public sealed record KeyCombination(bool Ctrl, bool Alt, bool Shift, int Key)
{
    /// Tab, Enter, Escape and Delete are left out, as Windows uses them with these keys itself. So are the keys whose place and sign differ between keyboards.
    private static readonly Dictionary<int, string> Names = Enumerable.Range('A', 26).Concat(Enumerable.Range('0', 10)).Select(k => (k, ((char)k).ToString()))
        .Concat(Enumerable.Range(0, 24).Select(i => (0x70 + i, $"F{i + 1}")))
        // The numbers from Space on. Four of them have no key here.
        .Concat("Space|Page Up|Page Down|End|Home|Left|Up|Right|Down|||||Insert".Split('|').Select((name, i) => (0x20 + i, name)).Where(k => k.name.Length > 0))
        .ToDictionary();

    /// Why it can't be a shortcut, or null. One key less, such as Ctrl+C, would take away what other programs need.
    public string? Problem =>
        !Names.ContainsKey(Key) ? Phrase.Of("This key can’t be used. Use a letter, a digit, an F key, an arrow, Space, Home, End, Insert, Page Up or Page Down.")
        : (Ctrl ? 1 : 0) + (Alt ? 1 : 0) + (Shift ? 1 : 0) < 2 ? Phrase.Of("Hold two of Ctrl, Alt and Shift with the key.") : null;

    /// What ToString wrote, or null.
    public static KeyCombination? Parse(string? text) => Read(text) is { Problem: null } read ? read : null;

    /// The same for a key that counts only in a window of ours, such as F5 or Ctrl+K.
    public static KeyCombination? Read(string? text)
    {
        var parts = (text ?? "").Split('+');
        bool Has(string name) => parts[..^1].Contains(name, StringComparer.OrdinalIgnoreCase);
        var key = Names.FirstOrDefault(n => n.Value.Equals(parts[^1], StringComparison.OrdinalIgnoreCase)).Key;
        var read = new KeyCombination(Has(nameof(Ctrl)), Has(nameof(Alt)), Has(nameof(Shift)), key);
        return key != 0 && read.ToString().Equals(text, StringComparison.OrdinalIgnoreCase) ? read : null;
    }

    /// As people read it: on a German keyboard, Ctrl is Strg. What is saved is ToString, which is the same in every language.
    public string Shown => InWords(ToString());

    /// The same for one that is written in the code, such as Alt+Up.
    public static string InWords(string written) => string.Join("+", written.Split('+').Select(Named));
    private static string Named(string key) => key switch
    {
        "Ctrl" => Phrase.Of("Ctrl", "a key"), "Alt" => Phrase.Of("Alt", "a key"), "Shift" => Phrase.Of("Shift", "a key"), "Enter" => Phrase.Of("Enter", "a key"), "Space" => Phrase.Of("Space", "a key"),
        "Page Up" => Phrase.Of("Page Up", "a key"), "Page Down" => Phrase.Of("Page Down", "a key"), "End" => Phrase.Of("End", "a key"), "Home" => Phrase.Of("Home", "a key"), "Insert" => Phrase.Of("Insert", "a key"),
        "Left" => Phrase.Of("Left", "a key"), "Up" => Phrase.Of("Up", "a key"), "Right" => Phrase.Of("Right", "a key"), "Down" => Phrase.Of("Down", "a key"),
        _ => key,
    };

    public override string ToString() => $"{(Ctrl ? "Ctrl+" : "")}{(Alt ? "Alt+" : "")}{(Shift ? "Shift+" : "")}{Names.GetValueOrDefault(Key, "?")}";
}
