using System.Runtime.InteropServices;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Where a sign is on the keyboard there is now.</summary>
internal sealed record SignKey(Key Key, bool WithShift);

/// <summary>The keys that zoom. Plus and minus are found by what they type, as some layouts have them on the row of numbers: minus is on the 6 of a
/// French keyboard, and plus on the 1 of a Czech one. A key that does something else in the window goes on doing that, and the zoom gets it where it is free.</summary>
internal static class ZoomKeys
{
    /// Replaced by tests, which can't change the keyboard.
    internal static Func<char, SignKey?> Find { get; set; } = OfWindows;

    /// 1 for larger, -1 for smaller, 0 for as at first, and null for any other key.
    public static int? Step(Key key, ModifierKeys modifiers) => Step(key, modifiers, Find);
    private static int? Step(Key key, ModifierKeys modifiers, Func<char, SignKey?> find) => (key, modifiers) switch
    {
        // Many keyboards have the plus above the equals sign, so Shift may be down with it.
        (Key.OemPlus, ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)) or (Key.Add, ModifierKeys.Control) => 1,
        (Key.OemMinus or Key.Subtract, ModifierKeys.Control) => -1,
        (Key.D0 or Key.NumPad0, ModifierKeys.Control) => 0,
        // AltGr counts as Ctrl and Alt, and writes a letter.
        (_, ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)) => Types(find('+'), key, modifiers) ? 1 : Types(find('-'), key, modifiers) ? -1 : null,
        _ => null,
    };

    private static bool Types(SignKey? sign, Key key, ModifierKeys modifiers) => sign is { } its && its.Key == key && its.WithShift == modifiers.HasFlag(ModifierKeys.Shift);

    /// Those that zoom on every keyboard, so nobody can choose them for something else.
    public static bool IsFixed(KeyCombination key) => Step(KeyInterop.KeyFromVirtualKey(key.Key), Held(key), _ => null) is not null;
    private static ModifierKeys Held(KeyCombination key) => (key.Ctrl ? ModifierKeys.Control : 0) | (key.Alt ? ModifierKeys.Alt : 0) | (key.Shift ? ModifierKeys.Shift : 0);

    /// The key with this sign, when it already does something else.
    private static KeyCombination? Taken(char sign, AppKeys keys) =>
        Find(sign) is { } its && new KeyCombination(true, false, its.WithShift, KeyInterop.VirtualKeyFromKey(its.Key)) is var key && (keys.Holder(key) is not null || keys.Elsewhere(key) is not null) ? key : null;

    /// For the list of keys, with only what works in the main window.
    public static string Spelled(AppKeys keys) => string.Join(Phrase.Comma, Taken('+', keys) is null ? Phrase.Of("Ctrl+Plus") : Phrase.Of("Ctrl+Plus of the number pad"), Taken('-', keys) is null ? Phrase.Of("Ctrl+Minus") : Phrase.Of("Ctrl+Minus of the number pad"), KeyCombination.InWords("Ctrl+0"));

    /// For the setting.
    public static string Note(AppKeys keys) => Phrase.Of("Also with Ctrl+Plus, Ctrl+Minus and Ctrl+0.")
        + (Taken('+', keys) is { } plus ? " " + Phrase.Of($"On your keyboard, the plus beside the letters is {plus.Shown}, which already does something else, so use that of the number pad.") : "")
        + (Taken('-', keys) is { } minus ? " " + Phrase.Of($"On your keyboard, the minus beside the letters is {minus.Shown}, which already does something else, so use that of the number pad.") : "");

    private static SignKey? OfWindows(char sign)
    {
        const int shift = 1;
        var found = VkKeyScanEx(sign, GetKeyboardLayout(0));
        // The low half is the key, the high one what has to be held down with it.
        return found == -1 || found >> 8 is not (0 or shift) ? null : new(KeyInterop.KeyFromVirtualKey(found & 0xFF), found >> 8 == shift);
    }

    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "VkKeyScanExW")] private static extern short VkKeyScanEx(char sign, nint layout);
}
