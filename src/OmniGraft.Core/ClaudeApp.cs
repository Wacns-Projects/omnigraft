using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>The version of Claude for Windows that is installed, and a newer one that Claude has downloaded and that waits, if there is one.</summary>
public sealed record ClaudeVersions(Version Installed, Version? Waiting = null)
{
    /// As Claude names its versions: the fourth number only when it isn't 0.
    public static string Short(Version version) => version.Revision == 0 ? version.ToString(3) : version.ToString();
}

public static class ClaudeApp
{
    // Every package on this PC, also one whose installation waits until Claude closes. Claude looks here too.
    private const string Packages = @"SOFTWARE\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\PackageRepository\Packages";

    /// Asks nobody but this PC. Null when the version can't be read.
    public static ClaudeVersions? Versions()
    {
        if (Apps.FindDesktop(Provider.Claude) is not { } app || !Version.TryParse(Apps.VersionOf(app.Exe), out var installed)) return null;
        return new(installed, app.AppUserModelId is { } id && Apps.PackageOf(app.Exe) is { } package ? Waiting(package, id[..id.IndexOf('!')]) : null);
    }

    /// Null when it has ended meanwhile.
    public static ClaudeMain? MainOf(Running.Entry entry)
    {
        try
        {
            using var process = Process.GetProcessById(entry.Id);
            return new(entry.Id, Running.StartOf(process), Apps.PackageOf(entry.Exe) is { } package ? Apps.PackageVersion(package) : null) { SetUp = Apps.PackageOf(entry.Exe) is null ? OldRun.OfSetUp(entry.Exe) : null };
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    /// The numbers of all programs of that name, also of helpers and of Claude Code. Much quicker than asking what each of them is.
    public static IReadOnlyList<int> Processes()
    {
        var found = Process.GetProcessesByName("claude");
        try { return found.Select(p => p.Id).Order().ToList(); }
        finally { foreach (var process in found) process.Dispose(); }
    }

    private static Version? Waiting(string installed, string family)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(Packages);
            return key is null ? null : Waiting(installed, key.GetSubKeyNames(), name =>
            {
                using var package = key.OpenSubKey(name);
                return package?.GetValue(nameof(Path)) is string folder && Path.IsPathFullyQualified(folder) && Apps.InFolder(folder, family) is not null;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return null; }
    }

    /// The newest of the packages that differ from the installed one only by a higher version.
    /// Windows keeps the names of versions that are long gone, so the files have to be there.
    internal static Version? Waiting(string installed, IEnumerable<string> names, Func<string, bool> hasFiles)
    {
        if (Apps.PackageVersion(installed) is not { } current) return null;
        return names.Where(n => IsSamePackage(n, installed)).Select(n => (Name: n, Version: Apps.PackageVersion(n)))
            .Where(p => p.Version > current).OrderByDescending(p => p.Version).FirstOrDefault(p => hasFiles(p.Name)).Version;
    }

    // Name_version_processor_resource_publisher.
    private static bool IsSamePackage(string name, string other)
    {
        var (a, b) = (name.Split('_'), other.Split('_'));
        return a.Length == 5 && b.Length == 5 && a.Where((part, i) => i != 1 && !part.Equals(b[i], StringComparison.OrdinalIgnoreCase)).FirstOrDefault() is null;
    }
}
