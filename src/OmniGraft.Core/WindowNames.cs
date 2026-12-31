using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace OmniGraft.Core;

/// <summary>Puts the name of an account behind the title of its app's window, and the account's icon on it, so that copies differ when somebody switches with Alt+Tab.
/// The apps write their title anew now and then, so it is looked at each time the open accounts are.</summary>
public static class WindowNames
{
    private sealed record Given(string Ending, string? File, Icon? Icon, nint Before);
    private static readonly Dictionary<nint, Given> given = [];
    /// Off until the settings say otherwise, so that the command changes no window.
    private static bool isOn;

    /// Turning it off takes everything back at once. So does the end of OmniGraft, as the icons end with it.
    public static void Turn(bool on)
    {
        lock (given)
        {
            isOn = on;
            if (on) return;
            foreach (var window in given.Keys.ToList()) TakeBack(window);
        }
    }

    /// <param name="icon">The account's own icon, or null when it has none.</param>
    internal static void Look(nint window, Account account, string? icon)
    {
        lock (given)
        {
            if (!isOn || account.IsDefault) return;
            foreach (var gone in given.Keys.Where(w => !IsWindow(w)).ToList()) Forget(gone);
            var ending = $" ({account.Name})";
            var had = given.GetValueOrDefault(window);
            if (TitleOf(window) is { Length: > 0 } title)
            {
                var plain = had is not null && title.EndsWith(had.Ending, StringComparison.Ordinal) ? title[..^had.Ending.Length] : title;
                if (title != plain + ending && !Send(window, plain + ending)) return;
            }
            if (had is not null && had.File == icon) { given[window] = had with { Ending = ending }; return; }
            Icon? its = null;
            try { its = icon is null ? null : new Icon(icon, 32, 32); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception) { }
            var before = had?.Before ?? 0;
            if (its is not null && SendMessageTimeout(window, SetIcon, Big, its.Handle, AbortIfHung, 200, out var was) != 0 && had?.Icon is null) before = was;
            given[window] = new(ending, icon, its, before);
            had?.Icon?.Dispose();
        }
    }

    private static void TakeBack(nint window)
    {
        if (given.GetValueOrDefault(window) is { } its && IsWindow(window))
        {
            if (TitleOf(window) is { } title && title.EndsWith(its.Ending, StringComparison.Ordinal)) Send(window, title[..^its.Ending.Length]);
            if (its.Icon is not null) SendMessageTimeout(window, SetIcon, Big, its.Before, AbortIfHung, 200, out _);
        }
        Forget(window);
    }

    private static void Forget(nint window) { if (given.Remove(window, out var its)) its.Icon?.Dispose(); }

    internal static string? TitleOf(nint window)
    {
        var text = new StringBuilder(1024);
        return GetWindowText(window, text, text.Capacity) > 0 ? text.ToString() : null;
    }

    /// False for a window that runs as administrator, or doesn't answer.
    private static bool Send(nint window, string title) => SendMessageTimeout(window, SetText, 0, title, AbortIfHung, 200, out _) != 0;

    private const uint SetText = 0x000C, SetIcon = 0x0080, AbortIfHung = 2;
    private const nint Big = 1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)] private static extern nint SendMessageTimeout(nint window, uint message, nint kind, string text, uint how, uint wait, out nint answer);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] private static extern nint SendMessageTimeout(nint window, uint message, nint kind, nint what, uint how, uint wait, out nint answer);
}
