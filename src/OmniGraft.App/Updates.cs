using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using OmniGraft.Core;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace OmniGraft.App;

/// <summary>New versions, from the releases of the project on GitHub. Nothing about the person or their accounts is sent.</summary>
internal sealed class Updates(IVelopackLocator? locator = null)
{
    public const string Project = "https://github.com/Wacns-Projects/omnigraft";
    private readonly Lazy<UpdateManager> manager = new(() => new(new GithubSource(Project, null, prerelease: false), null, locator));
    private UpdateInfo? found;

    public bool IsInstalled => manager.Value.IsInstalled;

    /// The newer version, or null when this is the newest. The portable copy has no installer to update it.
    public async Task<string?> FindAsync()
    {
        if (!IsInstalled)
            throw new GraftException($"This copy wasn't installed, so it can't update itself. New versions are at {Project}/releases.");
        try { found = await manager.Value.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromMinutes(1)); }
        catch (Exception e) when (IsConnection(e)) { throw new GraftException("GitHub couldn't be reached to check for updates. Try again later."); }
        return found?.TargetFullRelease.Version.ToString();
    }

    private static readonly HttpClient web = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 1 << 20, DefaultRequestHeaders = { { "User-Agent", "OmniGraft" } } };

    /// The newest published version, from the small file that every release has. Unlike FindAsync this doesn't count towards
    /// the few questions GitHub answers in an hour, so it can be asked often. Null when there is no answer to go by.
    public static async Task<string?> NewestAsync()
    {
        try { return Newest(await web.GetStringAsync($"{Project}/releases/latest/download/releases.win.json")); }
        catch (Exception e) when (IsConnection(e) || e is TaskCanceledException) { return null; }
    }

    internal static string? Newest(string file)
    {
        try
        {
            using var read = JsonDocument.Parse(file);
            return read.RootElement.GetProperty("Assets").EnumerateArray().Select(a => a.GetProperty("Version").GetString())
                .Where(v => Version.TryParse(v, out _)).MaxBy(v => Version.Parse(v!));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// Velopack checks the download against the checksum in the release before keeping it.
    public async Task DownloadAsync(Action<int> progress, CancellationToken cancel)
    {
        var update = found ?? throw new GraftException("Check for updates first.");
        try { await manager.Value.DownloadUpdatesAsync(update, progress, cancel); }
        catch (Exception e) when (IsConnection(e)) { throw new GraftException("The update couldn't be downloaded. Check your connection, then try again."); }
    }

    /// Waits for this program to end, installs the update and opens it again, or the old version if that fails. Without the
    /// updater's window, whose only button did nothing. Its messages are gone too, so MainModel.SayIfUpdateFailed has our own.
    public void InstallAfterExit()
    {
        StopIfInUse();
        manager.Value.WaitExitThenApplyUpdates(found?.TargetFullRelease ?? throw new GraftException("Check for updates first."), silent: true, restart: true);
    }

    /// Installing ends everything that runs from the program's folder, which would cut off a session in a terminal.
    private static void StopIfInUse()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "cli");
        // First those of a person, because nothing starts the ones that stay with sessions again if there is no update then.
        // Those that asked something were handed back just now, and need a moment to end.
        if (IsStillInUse(process => !CommandLine.EndsWhenAsked(process), 10)) throw InTerminal();
        // New ones end at once for as long as this is held.
        using var ends = HookListen.EndAll(Path.Combine(folder, "omnigraft.exe"));
        if (IsStillInUse(null, 20)) throw InTerminal();

        bool IsStillInUse(Func<int, bool>? which, int waits)
        {
            for (var wait = 0; wait < waits && InUse(folder, which); wait++) Thread.Sleep(100);
            return InUse(folder, which);
        }
        static GraftException InTerminal() => new GraftException("The omnigraft command is still running in a terminal. Finish there and close it, then install the update.");
    }

    internal static bool InUse(string folder, Func<int, bool>? which = null)
    {
        var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var found = false;
        foreach (var process in Process.GetProcessesByName("omnigraft"))
            using (process)
            {
                try { found |= process.MainModule?.FileName.StartsWith(start, StringComparison.OrdinalIgnoreCase) == true && which?.Invoke(process.Id) != false; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { } // It ended, or belongs to someone else.
            }
        return found;
    }

    /// A download this size could cost money, for example through a phone. Unknown counts as not metered, like in Windows.
    public static bool IsMetered()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!;
            ((INetworkCostManager)Activator.CreateInstance(type)!).GetCost(out var cost, 0);
            const uint fixedPlan = 2, payPerUse = 4, overLimit = 0x10000, roaming = 0x40000;
            return (cost & (fixedPlan | payPerUse | overLimit | roaming)) != 0;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }

    [ComImport, Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INetworkCostManager { void GetCost(out uint cost, nint address); }

    private static bool IsConnection(Exception e) => e is HttpRequestException or HttpIOException or TimeoutException
        or IOException { InnerException: SocketException } or TaskCanceledException { InnerException: TimeoutException };
}
