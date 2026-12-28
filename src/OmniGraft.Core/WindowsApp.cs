using System.Security;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>The app for Windows of a maker of whom OmniGraft knows only the command so far. It is only named, so that nobody reads that what they have open isn't there. Known of Kimi.</summary>
public static class WindowsApp
{
    /// Its program, or null.
    public static string? Find(Provider app) => app == Provider.Kimi ? Find(Apps.Local, Saved) : null;

    /// Its installer offers another folder too, which Windows' own list of programs knows.
    internal static string? Find(string local, Func<IEnumerable<string>> saved)
    {
        var usual = Path.Combine(local, "Programs", "Kimi", "Kimi.exe");
        return Is(usual) ? usual : saved().Select(i => i.Split(',')[0].Trim('"', ' ')).FirstOrDefault(Is);
    }

    /// Whether a program called kimi is that app and not the command. All that is made with Electron has this file beside it, and no command has.
    internal static bool Is(string file) => Path.GetFileName(file).Equals("Kimi.exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(file)
        && File.Exists(file) && File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "resources.pak"));

    /// The icons of the programs with that name, each a program with a number behind it.
    private static List<string> Saved()
    {
        var found = new List<string>();
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var all = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (var name in all?.GetSubKeyNames() ?? [])
                {
                    using var its = all!.OpenSubKey(name);
                    if (its?.GetValue("DisplayName") is string title && title.StartsWith("Kimi", StringComparison.OrdinalIgnoreCase) && its.GetValue("DisplayIcon") is string icon) found.Add(icon);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
        return found;
    }
}
