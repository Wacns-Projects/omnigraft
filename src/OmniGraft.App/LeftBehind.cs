using System.Runtime.InteropServices;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A window above ours. Round says how much of each corner can be missing.</summary>
internal sealed record Cover(ScreenBox Box, int Round = 0);

/// <summary>Whether nobody can see the window now: it isn't the active one, and it is wholly covered by others or on another virtual desktop. When in doubt it is seen.</summary>
internal static class LeftBehind
{
    /// Where it is among the others, or null when somebody may see or use it.
    public static LeftWindow? Look(nint window, IReadOnlyList<ScreenBox> screens)
    {
        if (IsIconic(window) || !IsWindowVisible(window) || WindowFamily.Has(window, WindowFamily.InFront())) return null;
        // Somebody who keeps it above others wants to see it.
        if ((GetWindowLongPtr(window, ExtendedStyle) & OnTop) != 0) return null;
        var desktop = Attribute(window, Cloaked) is 0 ? default(Guid) : Desktops.OtherOf(window);
        if (desktop is null || Shown(window) is not { } box) return null;
        var isElsewhere = desktop != default(Guid);
        GetWindowThreadProcessId(window, out var ours);
        var (above, covers, found) = (new List<OtherAbove>(), new List<Cover>(), false);
        EnumWindows((other, _) =>
        {
            if (other == window) { found = true; return false; }
            GetWindowThreadProcessId(other, out var process);
            if (process == ours || !IsWindowVisible(other) || IsIconic(other)) return true;
            // Those of another desktop are cloaked like ours.
            if (isElsewhere ? Desktops.Of(other) != desktop : Attribute(other, Cloaked) is not 0) return true;
            above.Insert(0, new(other, process));
            if (!isElsewhere && CoverOf(other, screens) is { } cover) covers.Add(cover);
            return true;
        }, 0);
        const int enough = 40;
        return found && (isElsewhere || IsCovered([.. screens.Select(box.And)], covers)) ? new() { Desktop = desktop.Value, Above = [.. above.Take(enough)] } : null;
    }

    /// The desktop with its icons, which is a window too and under all others.
    internal static bool IsDesktop(nint window)
    {
        var name = new char[64];
        return new string(name, 0, GetClassName(window, name, name.Length)) is "Progman" or "WorkerW";
    }

    /// Whether nothing is left of these parts. False when there are none, as then nobody knows where the window is.
    internal static bool IsCovered(IReadOnlyList<ScreenBox> parts, IEnumerable<Cover> covers)
    {
        List<ScreenBox> left = [.. parts.Where(HasSize)];
        if (left.Count == 0) return false;
        // Two boxes that leave the corners out.
        foreach (var cover in covers)
            foreach (var solid in cover.Round == 0 ? [cover.Box] : new[] { Less(cover.Box, cover.Round, 0), Less(cover.Box, 0, cover.Round) })
                if (HasSize(solid)) left = [.. left.SelectMany(l => Without(l, solid))];
        return left.Count == 0;
    }

    private static bool HasSize(ScreenBox box) => box is { Width: > 0, Height: > 0 };
    private static ScreenBox Less(ScreenBox box, int beside, int above) => new(box.Left + beside, box.Top + above, box.Width - 2 * beside, box.Height - 2 * above);

    /// Above, below, left and right of the part that both have.
    private static IEnumerable<ScreenBox> Without(ScreenBox box, ScreenBox other)
    {
        var both = box.And(other);
        if (!HasSize(both)) return [box];
        return new ScreenBox[]
        {
            new(box.Left, box.Top, box.Width, both.Top - box.Top), new(box.Left, both.Bottom, box.Width, box.Bottom - both.Bottom),
            new(box.Left, both.Top, both.Left - box.Left, both.Height), new(both.Right, both.Top, box.Right - both.Right, both.Height),
        }.Where(HasSize);
    }

    /// Null for one that something can be seen through, or that isn't a window of a program: a bar, a hint, a picture over the screen, or the desktop itself.
    private static Cover? CoverOf(nint window, IReadOnlyList<ScreenBox> screens)
    {
        const long title = 0xC00000, tool = 0x80, clickThrough = 0x20, neverActive = 0x08000000, layered = 0x80000, drawsItself = 0x200000;
        const uint byColour = 1, byAlpha = 2;
        var kind = GetWindowLongPtr(window, ExtendedStyle);
        if ((kind & (tool | clickThrough | neverActive)) != 0) return null;
        // Windows doesn't say what those without a title that draw everything themselves leave free, such as a counter over a game.
        if ((kind & drawsItself) != 0 && (GetWindowLongPtr(window, Style) & title) != title) return null;
        if ((kind & layered) != 0 && !(GetLayeredWindowAttributes(window, out _, out var alpha, out var by) && (by & byColour) == 0 && ((by & byAlpha) == 0 || alpha == 255))) return null;
        var name = new char[64];
        if (new string(name, 0, GetClassName(window, name, name.Length)) is "Progman" or "WorkerW" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow") return null;
        if (HasShape(window) || Shown(window) is not { } box) return null;
        // Windows 11 rounds the corners, but not of one that fills the screen or a part of it.
        var isSquare = IsZoomed(window) || IsBesideOthers(window) || screens.Any(s => box.And(s) == s);
        return new(box, isSquare ? 0 : (int)Math.Ceiling(8 * GetDpiForWindow(window) / 96.0));
    }

    /// Without the part of the frame that can't be seen.
    private static ScreenBox? Shown(nint window) =>
        DwmGetWindowAttribute(window, 9, out Box r, Marshal.SizeOf<Box>()) == 0 ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : null;

    /// Some programs cut their window to a form. Windows 11 doesn't do that for round corners.
    private static bool HasShape(nint window) => GetWindowRgnBox(window, out _) != 0;

    /// Put beside others by Windows, such as in one half of the screen.
    private static bool IsBesideOthers(nint window)
    {
        try { return IsWindowArranged(window); }
        catch (EntryPointNotFoundException) { return false; }
    }

    /// Null when Windows doesn't tell.
    private static int? Attribute(nint window, int which) => DwmGetWindowAttribute(window, which, out int value, sizeof(int)) == 0 ? value : null;

    private const int Style = -16, ExtendedStyle = -20, Cloaked = 14;
    private const long OnTop = 0x8;
    private delegate bool Each(nint window, nint _);
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, nint _);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowArranged(nint window);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern int GetWindowRgnBox(nint window, out Box box);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint window, out uint colour, out byte alpha, out uint by);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int GetClassName(nint window, [Out] char[] name, int length);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int which);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out Box value, int size);
}

/// <summary>The virtual desktops of Windows. Only what Windows documents, which is little: where a window is, and to move one of our own.</summary>
internal static class Desktops
{
    /// The one that the window is on, or null when it is on the one on screen or Windows doesn't tell.
    public static Guid? OtherOf(nint window)
    {
        try { return Manager() is var its && its.IsWindowOnCurrentVirtualDesktop(window, out var isHere) == 0 && isHere == 0 && its.GetWindowDesktopId(window, out var id) == 0 && id != default ? id : null; }
        catch (Exception e) when (e is COMException or InvalidCastException) { return null; }
    }

    /// Of any window. Null when Windows doesn't tell.
    public static Guid? Of(nint window)
    {
        try { return Manager().GetWindowDesktopId(window, out var id) == 0 && id != default ? id : null; }
        catch (Exception e) when (e is COMException or InvalidCastException) { return null; }
    }

    /// Windows notices a new window only a moment after it is shown.
    public static async Task<bool> MoveAsync(nint window, Guid desktop, Func<bool> goesOn)
    {
        try
        {
            var its = Manager();
            for (var i = 0; i < 40 && goesOn(); i++, await Task.Delay(50))
                if (its.MoveWindowToDesktop(window, desktop) == 0 && its.GetWindowDesktopId(window, out var now) == 0 && now == desktop) return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        return false;
    }

    private static IVirtualDesktopManager Manager() => (IVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new("AA509086-5CA9-4C25-8F95-589D3C07B48A"))!)!;

    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint window, out int isHere);
        [PreserveSig] int GetWindowDesktopId(nint window, out Guid desktop);
        [PreserveSig] int MoveWindowToDesktop(nint window, in Guid desktop);
    }
}
