using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Puts a small picture on the corner of a taskbar button, also of another program's window. A program can have only one at a time,
/// and the last one put there shows.</summary>
public static class TaskbarBadge
{
    /// Icon is 0 to take it away. Text is read out by a screen reader. False when Windows didn't take it, or the window is gone.
    public static bool Set(nint window, nint icon, string text)
    {
        if (!IsWindow(window)) return false;
        try
        {
            var list = (ITaskbarList3)new TaskbarList();
            list.HrInit();
            return list.SetOverlayIcon(window, icon, icon == 0 ? null : text) >= 0;
        }
        // No taskbar, such as while Explorer starts again.
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }

    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] private class TaskbarList;

    /// Only the last one is used, but each stands for its place in the list.
    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(nint window);
        void DeleteTab(nint window);
        void ActivateTab(nint window);
        void SetActiveAlt(nint window);
        void MarkFullscreenWindow(nint window, int on);
        void SetProgressValue(nint window, ulong done, ulong all);
        void SetProgressState(nint window, int state);
        void RegisterTab(nint tab, nint window);
        void UnregisterTab(nint tab);
        void SetTabOrder(nint tab, nint before);
        void SetTabActive(nint tab, nint window, int flags);
        void ThumbBarAddButtons(nint window, int count, nint buttons);
        void ThumbBarUpdateButtons(nint window, int count, nint buttons);
        void ThumbBarSetImageList(nint window, nint images);
        [PreserveSig] int SetOverlayIcon(nint window, nint icon, [MarshalAs(UnmanagedType.LPWStr)] string? text);
    }
}
