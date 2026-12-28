using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What is behind the pages of a window: what Windows gives every app, more of what is behind the window, one colour, or a picture.</summary>
internal enum WindowBack { Windows, SeeThrough, Solid, Picture }

/// <summary>Paints the background of every ordinary window, open or opened later. The panel, the mini window and other small ones have a background of their own and stay solid, in the colour of the scheme.</summary>
internal static class WindowPaint
{
    private const int BackdropKind = 38, CaptionColour = 35, Mica = 2, Acrylic = 3, UsualCaption = -1;
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    /// Replaced by tests.
    internal static Action<nint, int, int> Set { get; set; } = (window, attribute, value) => _ = DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));

    private static bool listens;
    private static Brush? paint;
    private static Color? caption;
    private static bool isAcrylic;
    /// The windows that got their background here, so that only that is ever taken away.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> painted = [];

    /// Those with a background of their own, such as the mini window, that got only the colour of their title bar.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> titled = [];

    /// Null leaves the window as Windows has it.
    internal static Brush? Of(WindowBack back, Color? page, bool isDark, bool isHighContrast, bool seesThrough, Brush? picture)
    {
        if (isHighContrast || back == WindowBack.Windows && page is null) return null;
        if (back == WindowBack.Picture && picture is not null) return picture;
        var its = page ?? Shade.UsualPage(isDark);
        return AppColours.Fixed(back is WindowBack.Windows or WindowBack.SeeThrough && seesThrough ? Shade.Veiled(its) : its);
    }

    /// Something else than one colour is behind text.
    internal static bool IsUneven(Brush? paint) => paint is not null and not SolidColorBrush { Color.A: 255 };

    /// <param name="whyNot">Why Windows lets nothing shine through now, or "".</param>
    public static void Choose(WindowBack back, Color? page, bool isDark, bool isHighContrast, string whyNot, Brush? picture)
    {
        paint = Of(back, page, isDark, isHighContrast, whyNot.Length == 0, picture);
        caption = paint is null ? null : page ?? Shade.UsualPage(isDark);
        isAcrylic = paint is not null && back == WindowBack.SeeThrough && whyNot.Length == 0;
        if (!listens && paint is null) return;
        if (!listens)
        {
            listens = true;
            // It comes before the first picture of a window. Loaded doesn't come to every one.
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => Begin((Window)s)));
        }
        foreach (var window in PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => s.CheckAccess()).Select(s => s.RootVisual).OfType<Window>().ToList()) Dress(window);
    }

    private static void Begin(Window window)
    {
        if (paint is null || ReferenceEquals(window.Background, paint)) return;
        Dress(window);
        // WPF gives a new window Mica at its own time.
        if (isAcrylic) window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Dress(window));
    }

    private static void Dress(Window window)
    {
        if (window.AllowsTransparency || window.WindowStyle == WindowStyle.None) return;
        var isOurs = painted.TryGetValue(window, out _);
        if (!isOurs && window.ReadLocalValue(Window.BackgroundProperty) != DependencyProperty.UnsetValue) { DressTitle(window); return; }
        if (!isOurs && paint is null) return;
        if (paint is null) { window.ClearValue(Window.BackgroundProperty); painted.Remove(window); }
        else { window.Background = paint; if (!isOurs) painted.Add(window, window); }
        if (new WindowInteropHelper(window).Handle is not (not 0 and var handle)) return;
        Set(handle, CaptionColour, Caption);
        // WPF sets Mica again with every change of the theme, and takes it away in high contrast.
        if (!SystemParameters.HighContrast) Set(handle, BackdropKind, isAcrylic ? Acrylic : Mica);
    }

    private static int Caption => caption is { } its ? its.R | its.G << 8 | its.B << 16 : UsualCaption;
    private static void DressTitle(Window window)
    {
        if (caption is null && !titled.Remove(window) || new WindowInteropHelper(window).Handle is not (not 0 and var handle)) return;
        if (caption is not null) titled.AddOrUpdate(window, window);
        Set(handle, CaptionColour, Caption);
    }

    [StructLayout(LayoutKind.Sequential)] private struct PowerNow { public byte Line, Battery, Percent, Saver; public int Left, Full; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerNow now);

    private const int RemoteSession = 0x1000;
    /// WPF has the same, but only as it was when the app began.
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    private delegate uint Heard(nint context, uint kind, nint setting);
    [StructLayout(LayoutKind.Sequential)] private struct Listener { public nint Call, Context; }
    [DllImport("powrprof.dll")] private static extern uint PowerSettingRegisterNotification(in Guid setting, uint flags, in Listener listener, out nint handle);
    /// Kept, as Windows calls it for as long as the app runs.
    private static Heard? heard;
    /// Calls when the battery saver goes on or off, from a thread of Windows, and once at the start. No other event of Windows is sure to tell.
    internal static void HearSaver(Action changed)
    {
        const uint call = 2;
        heard = (_, _, _) => { changed(); return 0; };
        _ = PowerSettingRegisterNotification(new("E00958C0-C213-4ACE-AC77-FECCED2EEEA5"), call, new() { Call = Marshal.GetFunctionPointerForDelegate<Heard>(heard) }, out _);
    }

    /// Why nothing shines through now, as Windows itself then paints one colour. "" while it can.
    public static string WhyNot() => WhyNot(IsAllowed(), GetSystemPowerStatus(out var now) && now.Saver == 1, GetSystemMetrics(RemoteSession) != 0, Environment.OSVersion.Version.Build);
    internal static string WhyNot(bool isAllowed, bool isSaving, bool isRemote, int build) =>
        // From then on, Windows has what WPF asks it for. Before, black would be behind the window.
        build < 22621 ? Phrase.Of("This version of Windows lets nothing shine through, so windows have one colour.") : !isAllowed ? Phrase.Of("Transparency effects are off in Windows, under Settings > Personalisation > Colours, so windows have one colour.") : isSaving ? Phrase.Of("The battery saver is on, so windows have one colour until it is off.")
        : isRemote ? Phrase.Of("Over Remote Desktop, windows have one colour.") : "";

    private static bool IsAllowed()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            return key?.GetValue("EnableTransparency") is not 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return true; }
    }
}
