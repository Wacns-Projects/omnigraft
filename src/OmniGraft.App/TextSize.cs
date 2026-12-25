using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>How large everything is: the "Text size" setting in Windows, which WPF doesn't apply by itself, times what the person chose here.
/// Every window reads Scale when it is made. One that stays open for long also calls Follow, and OpenDialogs sees to the others.</summary>
internal static class TextSize
{
    /// The most that Windows offers. Every window was made to fit up to this, so both together don't go past it.
    public const double Most = 2.25;

    private static double windows = Read(), zoom = 1;
    private static bool isFixed;

    public static double Scale
    {
        get => Math.Min(windows * zoom, Most);
        // For pictures and tests, before there is a window.
        set => (windows, zoom, isFixed) = (value, 1, true);
    }

    /// The text size of Windows alone.
    public static double Windows { get => windows; internal set { if (windows == value) return; windows = value; Tell(); } }

    /// What the person chose in OmniGraft. MainModel sets it.
    public static double Zoom { get => zoom; set { if (zoom == value) return; zoom = value; Tell(); } }

    /// Whether a zoom changes anything, or is more than there may be together with Windows' own size.
    public static bool Fits(int percent) => percent <= 100 || windows * percent / 100 <= Most;

    /// The size in Windows may be another one now.
    public static void LookAgain() { if (!isFixed) Windows = Read(); }

    /// Either of the two is another one now.
    public static event Action? Changed;

    private static void Tell()
    {
        Changed?.Invoke();
        OpenDialogs.Follow();
    }

    /// Does it now and whenever the size changes, for as long as the window is there. It is told how many times larger than before everything is.
    public static void Follow(Window window, FrameworkElement root, Action<double> fit)
    {
        var last = Scale;
        void Apply(double times)
        {
            root.LayoutTransform = new ScaleTransform(Scale, Scale);
            fit(times);
        }
        void Again()
        {
            // Tests have windows on more than one thread.
            if (!window.CheckAccess()) return;
            var times = Scale / last;
            last = Scale;
            if (times != 1) Apply(times);
        }
        Apply(1);
        Changed += Again;
        window.Closed += (_, _) => Changed -= Again;
    }

    private static double Read() => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Accessibility", "TextScaleFactor", 100) is int percent
        ? Math.Clamp(percent, 100, 225) / 100.0 : 1;
}
