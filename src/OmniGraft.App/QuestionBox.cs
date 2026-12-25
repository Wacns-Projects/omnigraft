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
        return owner is null ? MessageBox.Show(text, title, buttons, image, usual) : MessageBox.Show(owner, text, title, buttons, image, usual);
    };

    public static bool Asks(Window? owner, string text, string title = "OmniGraft", MessageBoxImage image = MessageBoxImage.Warning) => Ask(owner, text, title, MessageBoxButton.OKCancel, image) == MessageBoxResult.OK;

    /// Cancel also when the names were hidden meanwhile.
    public static MessageBoxResult Ask(Window? owner, string text, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        var before = hidden;
        var answer = Show(owner, text, title, buttons, image);
        return before == hidden ? answer : MessageBoxResult.Cancel;
    }

    public static void Tell(Window? owner, string text) => Show(owner, text, "OmniGraft", MessageBoxButton.OK, MessageBoxImage.Warning);

    /// Those of Windows that are open on this thread, also one to choose a file in, as it shows the names of files.
    public static void CloseAll()
    {
        hidden++;
        foreach (var window in Open()) PostMessage(window, 0x10, 0, 0); // WM_CLOSE
    }

    internal static IReadOnlyList<nint> Open()
    {
        var found = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            var kind = new StringBuilder(16);
            if (IsWindowVisible(window) && GetClassName(window, kind, kind.Capacity) > 0 && kind.ToString() == "#32770") found.Add(window);
            return true;
        }, 0);
        return found;
    }

    private delegate bool Look(nint window, nint more);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, Look look, nint more);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int longest);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint more, nint most);
}
