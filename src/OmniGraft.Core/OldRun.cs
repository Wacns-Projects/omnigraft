namespace OmniGraft.Core;

/// <summary>An app that is open in an older version than the one that is installed. An update leaves such a one running until it is closed.</summary>
public sealed record OldRun(string Runs, string Installed)
{
    /// By the folder that the open program was started from. Null when it is the installed version, or when nobody can tell: Antigravity's installer puts a new version
    /// in the same folder, so there the folder says nothing.
    public static OldRun? Of(string exe, Apps.Desktop app)
    {
        var (runs, installed) = app.AppUserModelId is null ? (OfSetUp(exe), Newest(Path.GetDirectoryName(app.Exe)!)) : (OfPackage(exe), OfPackage(app.Exe));
        return runs is not null && installed is not null && runs < installed ? new(ClaudeVersions.Short(runs), ClaudeVersions.Short(installed)) : null;
    }

    private static Version? OfPackage(string exe) => Apps.PackageOf(exe) is { } package ? Apps.PackageVersion(package) : null;

    /// The installer of the .exe version keeps each version in a folder of its own, app-1.2.3, and the newest is the one that opens next.
    internal static Version? OfSetUp(string exe) => Path.GetFileName(Path.GetDirectoryName(exe)) is { } name && name.StartsWith("app-", StringComparison.OrdinalIgnoreCase)
        && Version.TryParse(name["app-".Length..], out var its) ? new(its.Major, its.Minor, Math.Max(its.Build, 0), Math.Max(its.Revision, 0)) : null;

    private static Version? Newest(string folder)
    {
        try { return Directory.EnumerateDirectories(folder, "app-*").Select(f => Path.Combine(f, "claude.exe")).Where(File.Exists).Select(OfSetUp).Max(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
