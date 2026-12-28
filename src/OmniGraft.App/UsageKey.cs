using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The key combination that shows usage from any program.</summary>
internal sealed class UsageKey(Settings settings, Action save) : AnywhereKey(() => settings.UsageKey, key => settings.UsageKey = key, save)
{
    public override string Name => Phrase.Of("your shortcut key for usage");
    protected override string Off => Phrase.Of("Off. Click the box and press a combination. From any program, it then shows the limits by the clock, and puts them away again. Two of Ctrl, Alt and Shift are needed, so that ordinary keys such as Ctrl+C stay free. A combination that a program uses only in its own window, such as Ctrl+Shift+T, no longer works there.");
    protected override string On => Phrase.Of($"{Text} shows the limits by the clock from any program, and puts them away again. A program that uses it only in its own window doesn’t get it any more.");
}

/// <summary>Has Windows tell when the combination is pressed. No other key is seen.</summary>
internal sealed class HotKey : IDisposable
{
    private const int Pressed = 0x0312, InUse = 1409;
    private readonly HwndSource window;
    private int id;
    private bool held;

    public HotKey(Action pressed)
    {
        const nint onlyMessages = -3;
        window = new(new HwndSourceParameters("OmniGraft shortcut") { ParentWindow = onlyMessages, WindowStyle = 0 });
        window.AddHook((nint _, int message, nint number, nint _, ref bool handled) =>
        {
            if (message != Pressed || !held || number != id) return 0;
            handled = true;
            pressed();
            return 0;
        });
    }

    internal nint Window => window.Handle;

    /// As UsageKey.Start wants it.
    public string? Take(KeyCombination? key)
    {
        if (key is not null)
        {
            if (Typed(key) is { } sign) return Phrase.Of($"On your keyboard, {key.Shown} types “{sign}”.");
            const uint alt = 1, ctrl = 2, shift = 4, once = 0x4000;
            if (!RegisterHotKey(window.Handle, id + 1, (key.Alt ? alt : 0) | (key.Ctrl ? ctrl : 0) | (key.Shift ? shift : 0) | once, (uint)key.Key))
                return Marshal.GetLastWin32Error() is var error && error == InUse ? Phrase.Of($"Another program already uses {key.Shown}.") : Phrase.Of($"Windows didn’t accept {key.Shown}: {new Win32Exception(error).Message}");
        }
        if (held) UnregisterHotKey(window.Handle, id);
        if (held = key is not null) id++;
        return null;
    }

    /// Ctrl+Alt is the same as AltGr, which types signs such as @ on many keyboards. They couldn't be typed any more.
    internal static string? Typed(KeyCombination key)
    {
        if (!key.Ctrl || !key.Alt) return null;
        var state = new byte[256];
        state[0x11] = state[0x12] = 0x80;
        if (key.Shift) state[0x10] = 0x80;
        var layouts = new nint[GetKeyboardLayoutList(0, null)];
        GetKeyboardLayoutList(layouts.Length, layouts);
        foreach (var layout in layouts)
        {
            var typed = new char[8];
            const uint leaveKeyboardAlone = 4;
            var count = ToUnicodeEx((uint)key.Key, MapVirtualKeyEx((uint)key.Key, 0, layout), state, typed, typed.Length, leaveKeyboardAlone, layout);
            // Less than none stands for an accent that waits for its letter.
            if (count != 0 && !char.IsControl(typed[0]) && !char.IsWhiteSpace(typed[0])) return new(typed, 0, Math.Abs(count));
        }
        return null;
    }

    public void Dispose()
    {
        Take(null);
        window.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, nint[]? layouts);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint key, uint how, nint layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, [Out] char[] typed, int size, uint flags, nint layout);
}
