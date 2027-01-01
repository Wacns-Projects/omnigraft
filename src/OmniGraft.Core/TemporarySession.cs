using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Runs an app's command once in a new folder of its own, which goes when the command ends: the sign-in, the history and the settings with it.
/// It is no account, and stands in no list. What it changes in the folder it works in stays, as that is the work.</summary>
public static partial class TemporarySession
{
    public const string Usage = "omnigraft temp <app> [--] [args...]";
    internal const string FolderName = "temporary";
    private const string Held = "in use", GoOn = "go on";
    [GeneratedRegex(@"^[0-9a-f]{8}\z")] internal static partial Regex Named();

    public static int Run(Provider app, IReadOnlyList<string> arguments, Action<string> say)
    {
        var (root, exe) = (AccountStore.DefaultRoot, Apps.Cli(app));
        if (EraseWork.IsUnderWay(root)) throw new GraftException(Phrase.Of("OmniGraft is erasing its data, so nothing can be opened now. If it isn’t, quit OmniGraft and open it again."));
        Sweep(root);
        using var place = Make(root, app);
        Launcher.Prepare(place.Account, Launcher.RealHome, Launcher.MovedFolders(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
        if (app == Provider.ChatGpt) CodexSandbox.Prepare(place.Account.HomeDir!, CodexSandbox.NewestHome(root, Launcher.DefaultCodexHome), root);
        var start = Launcher.StartInfo(Plan(place, exe, arguments));
        start.WorkingDirectory = Environment.CurrentDirectory;
        say($"A temporary session of {Apps.ProgramName(app)}. Its sign-in, history and settings are deleted when it ends. What it changes in {start.WorkingDirectory} stays.");

        using var together = Together.Begin();
        var gate = new System.Threading.Lock();
        // Closing the window ends this program some seconds later.
        using var closing = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => End());
        var code = 1;
        try { code = Launcher.WaitFor(start); }
        finally { End(); }
        say(Directory.Exists(place.Folder) ? $"Not all of it could be deleted, as a program still uses it. OmniGraft tries again later: {place.Folder}" : "The temporary session is deleted.");
        return code;

        void End()
        {
            lock (gate)
            {
                var goOn = together?.EndOthers() ?? [];
                if (app == Provider.ChatGpt) CodexSandbox.KeepSetup(place.Account.HomeDir!, root, Launcher.DefaultCodexHome);
                place.Delete(goOn);
            }
        }
    }

    internal static LaunchPlan Plan(Place place, string exe, IReadOnlyList<string> arguments)
    {
        // Codex would leave a server in the background that goes on when the session is over.
        var plan = Launcher.CliPlan(place.Account, exe, place.Account.Provider == Provider.ChatGpt ? ["-c", "features.daemon_auto_start=false", .. arguments] : arguments);
        return plan with { Environment = new Dictionary<string, string?>(plan.Environment, StringComparer.OrdinalIgnoreCase) { ["TEMP"] = place.Temp, ["TMP"] = place.Temp } };
    }

    internal static Place Make(string root, Provider app)
    {
        // Short, as Windows allows some files in it only a short path.
        var folder = Path.Combine(root, FolderName, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var held = new FileStream(Path.Combine(folder, Held), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var place = new Place(folder, new() { Provider = app, Name = "temporary", DataDir = Path.Combine(folder, "data"), HomeDir = Path.Combine(folder, "home"), Created = DateTimeOffset.Now }, held);
        Directory.CreateDirectory(place.Temp);
        return place;
    }

    /// <summary>The folder of one session. While it runs, a file in it is held, which Windows lets go of whatever ends this program.</summary>
    internal sealed class Place(string folder, Account account, FileStream held) : IDisposable
    {
        public string Folder => folder;
        public Account Account => account;
        public string Temp => Path.Combine(folder, "tmp");

        /// <param name="goOn">Programs that weren't ended. Their temporary files stay until they have, but nothing else does.</param>
        public void Delete(IReadOnlyList<ProgramId>? goOn = null)
        {
            string[] goes = [folder];
            if (goOn is { Count: > 0 } && Directory.Exists(folder))
                try
                {
                    File.WriteAllLines(Path.Combine(folder, GoOn), goOn.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Number} {p.Started.UtcTicks}")));
                    goes = [account.DataDir!, account.HomeDir!];
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            held.Dispose();
            // A program that was just ended lets go of its files a moment later.
            for (var i = 0; i < 20 && !goes.Aggregate(true, (all, its) => TryDelete(its) && all); i++) Thread.Sleep(100);
        }
        public void Dispose() => held.Dispose();
    }

    /// Deletes what sessions left whose terminal was ended, or the PC with it.
    internal static void Sweep(string root)
    {
        var place = new DirectoryInfo(Path.Combine(root, FolderName));
        if (!place.Exists || place.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        foreach (var folder in place.GetDirectories().Where(d => Named().IsMatch(d.Name)))
            if (!IsHeld(folder) && !GoesOn(folder)) TryDelete(folder.FullName);
        try { if (!place.EnumerateFileSystemInfos().Any()) place.Delete(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Whether a program that went on after the session still runs.
    private static bool GoesOn(DirectoryInfo folder)
    {
        try
        {
            if (Files.ReadIfThere(Path.Combine(folder.FullName, GoOn)) is not { } text) return false;
            var noted = text.Split('\n', StringSplitOptions.TrimEntries).ToHashSet();
            return new ProgramTable().All().Any(p => noted.Contains(string.Create(CultureInfo.InvariantCulture, $"{p.Id.Number} {p.Id.Started.UtcTicks}")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    private static bool IsHeld(DirectoryInfo folder)
    {
        try { using var _ = new FileStream(Path.Combine(folder.FullName, Held), FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        // Another one is making it just now, or most of it was deleted before.
        catch (FileNotFoundException) { return DateTime.UtcNow - folder.CreationTimeUtc < TimeSpan.FromMinutes(1); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// Links in it are taken away, and never followed.
    private static bool TryDelete(string folder)
    {
        try { Files.DeleteTree(folder); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return !Directory.Exists(folder); }
    }

    /// <summary>This program and all it starts, as Windows keeps them together. Those with a window of their own, such as a browser that was opened for the sign-in, are never ended.</summary>
    internal sealed class Together : IDisposable
    {
        private readonly nint job;
        private Together(nint job) => this.job = job;

        /// Before the first start, so that none can be missed. Null when Windows refuses, and then nothing but the command itself is known.
        public static Together? Begin()
        {
            var job = CreateJobObject(0, 0);
            if (job == 0) return null;
            if (AssignProcessToJobObject(job, GetCurrentProcess())) return new(job);
            CloseHandle(job);
            return null;
        }

        /// Hands back those that go on.
        public IReadOnlyList<ProgramId> EndOthers()
        {
            var table = new ProgramTable();
            // One can start another meanwhile.
            for (var i = 0; i < 5; i++)
            {
                var its = Numbers();
                var ends = Ending(table.All(), its, table.WithWindow(), Environment.ProcessId);
                if (ends.Count == 0) break;
                foreach (var number in ends)
                    try
                    {
                        using var process = Process.GetProcessById(number);
                        // Its number can be that of another program by now.
                        if (IsProcessInJob(process.SafeHandle, job, out var isIts) && isIts) { process.Kill(); process.WaitForExit(1000); }
                    }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
            }
            var left = Numbers();
            return [.. table.All().Where(p => p.Id.Number != Environment.ProcessId && left.Contains(p.Id.Number)).Select(p => p.Id)];
        }

        /// All of them but this one, those with a window, and what those started.
        internal static IReadOnlyList<int> Ending(IReadOnlyList<ProgramNow> running, IReadOnlySet<int> its, IReadOnlySet<int> withWindow, int own)
        {
            var numbers = running.Where(p => its.Contains(p.Id.Number)).ToDictionary(p => p.Id.Number);
            return [.. numbers.Keys.Where(n => n != own && !IsSpared(n))];

            bool IsSpared(int number)
            {
                for (var depth = 0; depth < 50 && number != own && numbers.TryGetValue(number, out var program); depth++)
                {
                    if (withWindow.Contains(number)) return true;
                    if (!numbers.TryGetValue(program.Parent, out var parent) || parent.Id.Started > program.Id.Started) return false;
                    number = program.Parent;
                }
                return false;
            }
        }

        private HashSet<int> Numbers()
        {
            for (var many = 256; many <= 1 << 16; many *= 4)
            {
                var size = 8 + many * nint.Size;
                var place = Marshal.AllocHGlobal(size);
                try
                {
                    if (!QueryInformationJobObject(job, 3, place, size, 0)) continue; // JobObjectBasicProcessIdList, and more than there is room for.
                    return [.. Enumerable.Range(0, Marshal.ReadInt32(place, 4)).Select(i => (int)Marshal.ReadIntPtr(place, 8 + i * nint.Size))];
                }
                finally { Marshal.FreeHGlobal(place); }
            }
            return [];
        }

        /// Ends nobody.
        public void Dispose() => CloseHandle(job);

        [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW")] private static extern nint CreateJobObject(nint security, nint name);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
        [DllImport("kernel32.dll")] private static extern bool QueryInformationJobObject(nint job, int kind, nint place, int size, nint needed);
        [DllImport("kernel32.dll")] private static extern bool IsProcessInJob(SafeHandle process, nint job, out bool isIn);
        [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    }
}
