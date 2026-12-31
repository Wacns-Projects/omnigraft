using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace OmniGraft.App;

/// <summary>Every small window of Windows with a question or a message. They are here together because one can name an account: when the names are hidden
/// while it is open, it closes, and a question counts as “No”.</summary>
internal static partial class QuestionBox
{
    /// How often the names were hidden, so that an answer from before counts for nothing.
    private static int hidden;

    /// Replaced by tests, which can't answer.
    internal static Func<Window?, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult> Show { get; set; } = (owner, text, title, buttons, image) =>
    {
        var usual = buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Cancel;
        return owner is null ? AboveAll(text, title, buttons, image, usual) : MessageBox.Show(owner, text, title, buttons, image, usual);
    };

    /// For a question that comes from the icon by the clock, and belongs to no window. Under one that is kept above others, nobody would see it.
    private static MessageBoxResult AboveAll(string text, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult usual)
    {
        const uint topmost = 0x40000, second = 0x100;
        // Cancel is the second of two and the third of three, and what Enter does.
        var first = usual switch { MessageBoxResult.Cancel when buttons == MessageBoxButton.YesNoCancel => 2 * second, MessageBoxResult.Cancel or MessageBoxResult.No => second, _ => 0u };
        return (MessageBoxResult)MessageBoxW(GetActiveWindow(), text, title, (uint)buttons | (uint)image | first | topmost);
    }

    public static bool Asks(Window? owner, string text, string title = "OmniGraft", MessageBoxImage image = MessageBoxImage.Warning) => Ask(owner, text, title, MessageBoxButton.OKCancel, image) == MessageBoxResult.OK;

    /// Cancel also when the names were hidden meanwhile.
    public static MessageBoxResult Ask(Window? owner, string text, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        if (Locking.Silences(owner)) return MessageBoxResult.Cancel;
        var before = hidden;
        var answer = Show(owner, text, title, buttons, image);
        return before == hidden ? answer : MessageBoxResult.Cancel;
    }

    public static void Tell(Window? owner, string text) { if (!Locking.Silences(owner)) Show(owner, text, "OmniGraft", MessageBoxButton.OK, MessageBoxImage.Warning); }

    /// Those of Windows that are open on this thread, also one to choose a file in, as it shows the names of files.
    public static void CloseAll()
    {
        hidden++;
        foreach (var window in Open()) PostMessage(window, 0x10, 0, 0); // WM_CLOSE
    }

    /// Also those that went away with the window, as they come back with it.
    internal static IReadOnlyList<nint> Open()
    {
        var found = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            var kind = new StringBuilder(16);
            if (GetClassName(window, kind, kind.Capacity) > 0 && kind.ToString() == "#32770") found.Add(window);
            return true;
        }, 0);
        return found;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint owner, string text, string title, uint style);
    [DllImport("user32.dll")] private static extern nint GetActiveWindow();
    private delegate bool Look(nint window, nint more);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, Look look, nint more);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int longest);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint more, nint most);
}
