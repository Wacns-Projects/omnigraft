using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The key combination that shows usage from any program, and what there is to say about it.</summary>
internal sealed class UsageKey(Settings settings, Action save) : Observable
{
    private const string Off = "Off. Click the box and press a combination. From any program, it then shows the limits by the clock, and puts them away again. "
        + "Two of Ctrl, Alt and Shift are needed, so that ordinary keys such as Ctrl+C stay free. A combination that a program uses only in its own window, such as Ctrl+Shift+T, no longer works there.";
    /// Asks Windows for a combination in place of the last one, or gives it back for null. Says what is wrong, or null.
    /// When something is, the last one stays.
    private Func<KeyCombination?, string?> take = _ => null;
    private bool works;
    /// Reads State out. Set while the box for the combination has the keyboard.
    public Action? Choosing { get; set; }

    public string Text => IsOn ? settings.UsageKey : "None";
    public bool IsOn => settings.UsageKey.Length > 0;
    /// Windows has it, and no other program does.
    public bool Works => IsOn && works;
    public string State { get => field ?? (IsOn ? WorksNow : Off); private set { field = value; Changed(""); } }
    private string WorksNow => $"{settings.UsageKey} shows the limits by the clock from any program, and puts them away again. A program that uses it only in its own window doesn’t get it any more.";

    public void Start(Func<KeyCombination?, string?> from)
    {
        take = from;
        TryAgain();
    }

    /// The other program may have given it back meanwhile.
    public void TryAgain()
    {
        if (works || KeyCombination.Parse(settings.UsageKey) is not { } key) return;
        var problem = take(key);
        works = problem is null;
        var state = works ? WorksNow : $"{key} doesn’t work now. {problem} OmniGraft keeps trying.";
        if (state != State) State = state;
    }

    public void Choose(KeyCombination key)
    {
        if (works && key.ToString() == settings.UsageKey) { State = WorksNow; return; }
        if ((key.Problem ?? (key.ToString() == KeyList.Names ? $"{KeyList.Names} hides names in OmniGraft." : take(key))) is { } problem)
        {
            State = problem + (key.Problem is null ? " Press another combination." : "") + (works ? $" {settings.UsageKey} still works." : "");
            return;
        }
        (settings.UsageKey, works) = (key.ToString(), true);
        save();
        State = WorksNow;
    }

    /// Windows gives the key for dictation to nobody else, so the box doesn't see it. False when no combination is being chosen.
    public bool IsDictationKey(string name)
    {
        if (Choosing is not { } tell) return false;
        State = $"{name} is your key for dictation. Hold two of Ctrl, Alt and Shift with a key." + (works ? $" {settings.UsageKey} still works." : "");
        tell();
        return true;
    }

    public void TurnOff()
    {
        take(null);
        (settings.UsageKey, works) = ("", false);
        save();
        State = Off;
    }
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
            if (Typed(key) is { } sign) return $"On your keyboard, {key} types “{sign}”.";
            const uint alt = 1, ctrl = 2, shift = 4, once = 0x4000;
            if (!RegisterHotKey(window.Handle, id + 1, (key.Alt ? alt : 0) | (key.Ctrl ? ctrl : 0) | (key.Shift ? shift : 0) | once, (uint)key.Key))
                return Marshal.GetLastWin32Error() is var error && error == InUse ? $"Another program already uses {key}." : $"Windows didn’t accept {key}: {new Win32Exception(error).Message}";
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
