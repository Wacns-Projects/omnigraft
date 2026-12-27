using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using OmniGraft.Core;
using Velopack;
using Velopack.Exceptions;
using Velopack.Locators;
using Velopack.Sources;

namespace OmniGraft.App;

/// <summary>An update waits for a command. The word of an account's own command says whose it is, also when it hasn't the name in it.</summary>
internal sealed class StillRunsException(string word) : GraftException(Text($"The {word} command"))
{
    private static string Text(string what) => $"{what} is still running in a terminal. Finish there and close it, then install the update.";
    public string Shown => HiddenNames.Hides && word != ShortCommands.Itself ? Text("A short command") : Message;
}

/// <summary>GitHub gave no answer, so nothing is known about what is out now.</summary>
internal sealed class NoConnectionException(string message) : GraftException(message);

/// <summary>New versions, from the releases of the project on GitHub. Nothing about the person or their accounts is sent.</summary>
/// <param name="shorts">The short commands that run now, with their processes.</param>
/// <param name="source">Only for tests.</param>
internal sealed class Updates(IVelopackLocator? locator = null, Func<IReadOnlyList<(string Word, int Process)>>? shorts = null, IUpdateSource? source = null)
{
    public const string Project = "https://github.com/Wacns-Projects/omnigraft";
    private readonly Lazy<UpdateManager> manager = new(() => new(source ?? new GithubSource(Project, null, prerelease: false, new UpdateDownloads()), null, locator));
    private UpdateInfo? found;

    public bool IsInstalled => manager.Value.IsInstalled;

    /// The newer version, or null when this is the newest. The portable copy has no installer to update it.
    public async Task<string?> FindAsync()
    {
        if (!IsInstalled)
            throw new GraftException($"This copy wasn't installed, so it can't update itself. New versions are at {Project}/releases.");
        if (Internet.Choice().Refusal is { } why) throw new NoConnectionException(why);
        try { found = await manager.Value.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromMinutes(1)); }
        catch (Exception e) when (IsGone(e)) { throw new GraftException("GitHub has no list of versions at the moment. Try again later."); }
        catch (Exception e) when (IsConnection(e)) { throw new NoConnectionException("GitHub couldn't be reached to check for updates. Try again later."); }
        return found?.TargetFullRelease.Version.ToString();
    }

    private static readonly HttpClient web = new(Internet.Handler(InternetUse.Updates, redirects: true)) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 1 << 20, DefaultRequestHeaders = { { "User-Agent", "OmniGraft" } } };

    /// The newest published version, from the small file that every release has. Unlike FindAsync this doesn't count towards
    /// the few questions GitHub answers in an hour, so it can be asked often. Null when there is no answer to go by.
    public static async Task<string?> NewestAsync()
    {
        try { return Newest(await web.GetStringAsync($"{Project}/releases/latest/download/releases.win.json")); }
        catch (Exception e) when (IsConnection(e) || e is TaskCanceledException or OfflineException) { return null; }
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
        // Velopack takes a file with this name for the whole package, whatever is in it.
        if (!HasDownload() && File.Exists(FileOf(update))) throw new GraftException("An older download of this version couldn't be deleted. Restart the PC, then try again.");
        try { await manager.Value.DownloadUpdatesAsync(update, progress, cancel); }
        catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
        catch (Exception e) when (IsGone(e)) { throw new GraftException($"OmniGraft {update.TargetFullRelease.Version} can't be downloaded any more. Try again to see what is out now."); }
        catch (ChecksumFailedException)
        {
            Drop();
            throw new GraftException($"The download of OmniGraft {update.TargetFullRelease.Version} isn't what was published. It was deleted. Try again to see what is out now.");
        }
        catch (Exception e) when (IsConnection(e)) { throw new GraftException("The update couldn't be downloaded. Check your connection, then try again."); }
    }

    private IVelopackLocator Place => locator ?? VelopackLocator.Current;
    private string FileOf(UpdateInfo update) => Path.Combine(Place.PackagesDir ?? "", Path.GetFileName(update.TargetFullRelease.FileName));

    /// Whether the version that was found last lies here whole, with the contents that are offered now. Anything else that waits to be
    /// installed was withdrawn, replaced or damaged, and is deleted.
    public bool HasDownload()
    {
        var file = found is null ? null : FileOf(found);
        if (file is not null && !IsAsOffered(file, found!.TargetFullRelease)) file = null;
        DeleteWaiting(except: file);
        return file is not null;
    }

    /// By the same checksums as Velopack after a download.
    private static bool IsAsOffered(string file, VelopackAsset offered)
    {
        try
        {
            using var its = File.OpenRead(file);
            if (its.Length != offered.Size) return false;
            var (sum, wanted) = string.IsNullOrEmpty(offered.SHA256) ? (SHA1.HashData(its), offered.SHA1) : (SHA256.HashData(its), offered.SHA256);
            return Convert.ToHexString(sum).Equals(wanted, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// Deletes what was downloaded and isn't installed yet.
    public void Drop() => DeleteWaiting(except: null);

    /// Never the package of the running version, which Velopack needs, or one before it. A file that can't be deleted now does no harm:
    /// nothing installs it by itself, and the next download looks at it again.
    private void DeleteWaiting(string? except)
    {
        if (!IsInstalled || Place is not { PackagesDir: { } folder, CurrentlyInstalledVersion: { } runs }) return;
        var here = Place.GetLocalPackages().ToLookup(p => p.Version > runs, p => Path.Combine(folder, Path.GetFileName(p.FileName)));
        // One that is damaged isn't among them, as its version can't be read.
        var waiting = here[true].Concat(found is null ? [] : [FileOf(found)]).Except(here[false], StringComparer.OrdinalIgnoreCase);
        foreach (var file in waiting.SelectMany(f => new[] { f, f + ".partial" }))
            try { if (!file.Equals(except, StringComparison.OrdinalIgnoreCase)) File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Waits for this program to end, installs the update and opens it again, or the old version if that fails. Without the
    /// updater's window, whose only button did nothing. Its messages are gone too, so MainModel.SayIfUpdateFailed has our own.
    /// <param name="byItself">Nobody pressed a button, so nothing at all that runs from the folder may be ended.</param>
    public void InstallAfterExit(bool withWindow, bool byItself = false, bool minimized = false)
    {
        var command = Path.Combine(Folder, "cli");
        if (!byItself) StopIfInUse(command, ConsoleHelper.Shared);
        // Begun since the first look. Those that end when asked aren't asked, as their session doesn't start them again.
        else if (IsInUse(command, ConsoleHelper.Shared) || OthersRun(Folder)) throw new StillRunsException("OmniGraft");
        manager.Value.WaitExitThenApplyUpdates(found?.TargetFullRelease ?? throw new GraftException("Check for updates first."), silent: true, restart: true, Options.AfterUpdate(withWindow, minimized));
    }

    /// Where the program is. Only tests have another one.
    internal string Folder { get; init; } = AppContext.BaseDirectory;

    /// Whether another program from this folder runs, such as the demo or an OmniGraft with a folder of accounts of its own. The omnigraft command is looked at apart, as some of those end when asked.
    internal static bool OthersRun(string folder)
    {
        var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var command = Path.Combine(start, "cli", ShortCommands.Itself + ".exe");
        var found = false;
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                if (found || process.Id == Environment.ProcessId || ProcessFile.Of(process) is not { } file) continue;
                found = file.Length == 0 ? CountsByName(process) : file.StartsWith(start, StringComparison.OrdinalIgnoreCase) && !file.Equals(command, StringComparison.OrdinalIgnoreCase);
            }
        return found;
    }

    /// Windows says nothing about one that runs as administrator, nor about that of somebody else who is signed in to this PC, which has an installation of its own.
    private static bool CountsByName(Process process)
    {
        try { using var own = Process.GetCurrentProcess(); return CountsByName(process.ProcessName, process.SessionId, own.SessionId); }
        // It has ended.
        catch (InvalidOperationException) { return false; }
    }
    internal static bool CountsByName(string name, int session, int own) => name == "OmniGraft" && session == own;

    /// Whether anything runs that installing would end, also what ends when asked. Only looks: nothing of it is asked to end.
    internal bool IsInUse(string folder, ConsoleHelper? helper)
    {
        using var rests = helper?.Rest();
        // Our own helper needs a moment to be gone.
        for (var wait = 0; wait < 10 && WordInUse(folder) is not null; wait++) Thread.Sleep(100);
        return WordInUse(folder) is not null;
    }

    /// Installing ends everything that runs from the program's folder, which would cut off a session in a terminal.
    internal void StopIfInUse(string folder, ConsoleHelper? helper)
    {
        using var rests = helper?.Rest();
        // First those of a person, because nothing starts the ones that stay with sessions again if there is no update then.
        // Those that asked something were handed back just now, and need a moment to end.
        if (StillInUse(process => !CommandLine.EndsWhenAsked(process), 10) is { } word) throw InTerminal(word);
        // New ones end at once for as long as this is held.
        using var ends = HookListen.EndAll(Path.Combine(folder, "omnigraft.exe"));
        if (StillInUse(null, 20) is { } other) throw InTerminal(other);

        string? StillInUse(Func<int, bool>? which, int waits)
        {
            for (var wait = 0; wait < waits && WordInUse(folder, which) is not null; wait++) Thread.Sleep(100);
            return WordInUse(folder, which);
        }
        static StillRunsException InTerminal(string word) => new(word);
    }

    /// What the person typed for the command that still runs, or null. What stands behind a short command is for the maker's command, so that one never ends when asked.
    internal string? WordInUse(string folder, Func<int, bool>? which = null) => InUse(folder, which) ? ShortCommands.Itself
        : shorts?.Invoke().Where(s => !s.Word.Equals(ShortCommands.Itself, StringComparison.OrdinalIgnoreCase) || which?.Invoke(s.Process) != false).Select(s => s.Word).FirstOrDefault();

    internal static bool InUse(string folder, Func<int, bool>? which = null, string name = ShortCommands.Itself)
    {
        var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var found = false;
        foreach (var process in Process.GetProcessesByName(name))
            using (process)
            {
                // One that Windows says nothing about, as when it runs as administrator, could be ours.
                found |= ProcessFile.Of(process) is { } file && (file.Length == 0 || file.StartsWith(start, StringComparison.OrdinalIgnoreCase)) && which?.Invoke(process.Id) != false;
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

    /// GitHub answered, and it isn't there.
    private static bool IsGone(Exception e) => e is HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone };
    private static bool IsConnection(Exception e) => e is HttpRequestException or HttpIOException or TimeoutException
        or IOException { InnerException: SocketException } or TaskCanceledException { InnerException: TimeoutException };
}
