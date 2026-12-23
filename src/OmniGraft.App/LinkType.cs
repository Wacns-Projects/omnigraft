using Microsoft.Win32;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Tells Windows, for this user only, that OmniGraft opens omnigraft links.</summary>
internal static class LinkType
{
    internal const string Usual = @"Software\Classes\" + ChatLink.Scheme;

    private static string Command(string exe) => $"\"{exe}\" --link \"%1\"";

    /// Writes only what differs, and leaves the entry of another program alone.
    public static void Sync(bool wanted, string exe, string key = Usual)
    {
        if (!wanted) { Remove(exe, key); return; }
        if (Said(key) is { } said && (said == Command(exe) || !MayReplace(said, exe))) return;
        using var root = Registry.CurrentUser.CreateSubKey(key);
        root.SetValue("", "URL:OmniGraft");
        root.SetValue("URL Protocol", "");
        using (var icon = root.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
        using var command = root.CreateSubKey(@"shell\open\command");
        command.SetValue("", Command(exe));
    }

    /// This program's own, or one that surely leads nowhere. One written in another way may well work.
    private static bool MayReplace(string said, string exe) =>
        said.Trim().Length == 0 || ExeOf(said) is { } its && (Files.Same(its, exe) || Path.IsPathFullyQualified(its) && !File.Exists(its));

    /// Only an entry that is this program's.
    public static void Remove(string exe, string key = Usual)
    {
        if (Said(key) is { } said && ExeOf(said) is { } its && Files.Same(its, exe)) Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
    }

    private static string? Said(string key)
    {
        using var command = Registry.CurrentUser.OpenSubKey(key + @"\shell\open\command");
        return command?.GetValue("") as string;
    }

    private static string? ExeOf(string command) => command.StartsWith('"') && command.IndexOf('"', 1) is > 1 and var end ? command[1..end] : null;
}
