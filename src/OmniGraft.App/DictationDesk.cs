using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;

namespace OmniGraft.App;

/// <summary>Where the keyboard goes: the window in front and the part of it that has the keyboard, as far as Windows knows.</summary>
internal readonly record struct TypingPlace(nint Window, nint Control);

/// <summary>The box that has the keyboard, as its program describes it. Browsers and many others draw all their boxes in one window, so only this tells them apart.</summary>
/// <param name="IsWhole">It is a whole window or page. Some programs say only that until they have been asked once.</param>
/// <param name="TakesNoText">A button, a list or a page that is only for reading. Letters and spaces could press it, or run a command of its program.</param>
internal readonly record struct TypingBox(bool IsPassword, string Id = "", bool IsWhole = false, bool TakesNoText = false)
{
    public bool WasLeftFor(TypingBox now) => Id.Length > 0 && !IsWhole && now.Id != Id;
}

/// <summary>What dictation needs from the person's keyboard, windows and clipboard. Used from the UI thread.</summary>
internal interface IDictationDesk : IDisposable
{
    event Action? KeyPressed, EscapePressed;
    /// Has Windows tell when this key is pressed, in place of the last one, or gives it back for null. False when it is taken.
    bool TakeKey(int? key);
    void TakeEscape(bool on);
    bool IsDown(int key);
    TypingPlace Front();
    /// Windows drops what a program types into one that runs with more rights, and doesn't say so.
    bool MayTypeInto(nint window);
    /// The box that has the keyboard now, or null when the program doesn't answer in time.
    Task<TypingBox?> BoxAsync();
    /// Types this and says how much of it Windows took.
    int Send(string text);
    void Copy(string text);
}

/// <summary>Asks for the box that has the keyboard. A program that hangs doesn't answer, so the wait has an end.</summary>
internal sealed class BoxQuestion(Func<TypingBox?> look, TimeSpan patience)
{
    private Task<TypingBox?>? asked;

    public async Task<TypingBox?> AskAsync()
    {
        using var limit = new CancellationTokenSource(patience);
        try
        {
            // An older question is about the box of that time, so its answer doesn't count. A second one beside it wouldn't be answered sooner.
            if (asked is { IsCompleted: false }) await asked.WaitAsync(limit.Token);
            return await (asked = Task.Run(look)).WaitAsync(limit.Token);
        }
        catch (OperationCanceledException) { return null; }
    }
}

/// <summary>The real one. It sees no other key than its own, and asks about that one only while it is held.</summary>
internal sealed class DictationDesk : IDictationDesk
{
    private const int KeyId = 1, EscapeId = 2, Escape = 0x1B;
    private readonly HwndSource window;
    private bool hasKey, hasEscape;
    private readonly BoxQuestion question = new(LookAtFront, TimeSpan.FromSeconds(2));

    public event Action? KeyPressed, EscapePressed;

    public DictationDesk()
    {
        const nint onlyMessages = -3;
        window = new(new HwndSourceParameters("OmniGraft dictation") { ParentWindow = onlyMessages, WindowStyle = 0 });
        window.AddHook((nint _, int message, nint id, nint _, ref bool handled) =>
        {
            if (message != 0x0312) return 0; // WM_HOTKEY
            handled = true;
            if (id == KeyId) KeyPressed?.Invoke();
            else if (id == EscapeId) EscapePressed?.Invoke();
            return 0;
        });
    }

    public bool TakeKey(int? key)
    {
        if (hasKey) UnregisterHotKey(window.Handle, KeyId);
        const uint once = 0x4000;
        hasKey = key is { } wanted && RegisterHotKey(window.Handle, KeyId, once, (uint)wanted);
        return hasKey || key is null;
    }

    public void TakeEscape(bool on)
    {
        if (on == hasEscape) return;
        if (on) hasEscape = RegisterHotKey(window.Handle, EscapeId, 0, Escape);
        else { UnregisterHotKey(window.Handle, EscapeId); hasEscape = false; }
    }

    public bool IsDown(int key) => GetAsyncKeyState(key) < 0;

    public TypingPlace Front()
    {
        var front = GetForegroundWindow();
        var state = new ThreadState { Size = Marshal.SizeOf<ThreadState>() };
        return new(front, front != 0 && GetGUIThreadInfo(GetWindowThreadProcessId(front, out _), ref state) ? state.Focus : 0);
    }

    public bool MayTypeInto(nint window)
    {
        GetWindowThreadProcessId(window, out var process);
        return Level(process) is { } its && its <= Level((uint)Environment.ProcessId);
    }

    /// The integrity level of a program, or null when Windows doesn't tell, as for one that runs as administrator.
    internal static int? Level(uint process)
    {
        const uint limited = 0x1000, query = 8;
        const int integrity = 25;
        var handle = OpenProcess(limited, false, process);
        if (handle == 0) return null;
        try
        {
            if (!OpenProcessToken(handle, query, out var token)) return null;
            try
            {
                var label = Marshal.AllocHGlobal(256);
                try
                {
                    if (!GetTokenInformation(token, integrity, label, 256, out _)) return null;
                    var sid = Marshal.ReadIntPtr(label);
                    return Marshal.ReadInt32(GetSidSubAuthority(sid, Marshal.ReadByte(GetSidSubAuthorityCount(sid)) - 1));
                }
                finally { Marshal.FreeHGlobal(label); }
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(handle); }
    }

    public Task<TypingBox?> BoxAsync() => question.AskAsync();

    private static readonly ControlType[] noText = [ControlType.ListItem, ControlType.TreeItem, ControlType.Button, ControlType.SplitButton, ControlType.CheckBox, ControlType.RadioButton, ControlType.Hyperlink, ControlType.MenuItem, ControlType.TabItem];

    private static TypingBox? LookAtFront()
    {
        try { return AutomationElement.FocusedElement is { } box ? LookAt(box) : null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    internal static TypingBox LookAt(AutomationElement box)
    {
        var kind = box.Current.ControlType;
        return new(box.Current.IsPassword, string.Join('.', box.GetRuntimeId() ?? []), kind == ControlType.Window || kind == ControlType.Pane || kind == ControlType.Document,
            noText.Contains(kind) || (kind == ControlType.Document || kind == ControlType.Edit) && IsOnlyForReading(box));
    }

    /// Browsers say this of a web page, and a text box can be locked. One that says nothing about it may be an editor, and so is one that can be written to where the cursor is.
    private static bool IsOnlyForReading(AutomationElement page) =>
        page.TryGetCurrentPattern(ValuePattern.Pattern, out var value) && ((ValuePattern)value).Current.IsReadOnly
        && !(page.TryGetCurrentPattern(TextPattern.Pattern, out var text) && ((TextPattern)text).GetSelection() is [var cursor, ..]
            && cursor.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is false);

    public int Send(string text) => Send(text, inputs => (int)SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()));

    internal static int Send(string text, Func<Input[], int> send)
    {
        var inputs = Inputs(text);
        // Down and up for each unit.
        var sent = send(inputs);
        // One that only went down would count as held.
        if (sent % 2 == 1) send([inputs[sent]]);
        return (sent + 1) / 2;
    }

    /// As signs, not as keys, so that it is the same on every keyboard.
    internal static Input[] Inputs(string text)
    {
        const uint up = 2, sign = 4;
        return text.SelectMany(c => new[] { new Input { Kind = 1, Scan = c, Flags = sign }, new Input { Kind = 1, Scan = c, Flags = sign | up } }).ToArray();
    }

    public void Copy(string text) => Clipboard.SetDataObject(ExportAccountsDialog.Secret(text), copy: true);

    public void Dispose()
    {
        TakeKey(null);
        TakeEscape(false);
        window.Dispose();
    }

    /// INPUT with its part for the keyboard. The part for the mouse, which is longer, decides the size.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    internal struct Input
    {
        [FieldOffset(0)] public uint Kind;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThreadState { public int Size, Flags; public nint Active, Focus, Capture, Menu, Moving, Caret; public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref ThreadState state);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int what, nint buffer, int size, out int needed);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthority(nint sid, int which);
}
