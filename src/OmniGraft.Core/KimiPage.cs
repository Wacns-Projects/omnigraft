using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>The web page that Kimi Code brings itself ("kimi web"), for accounts added here. The facts are from its public source, version 2.11.1:
/// each start and each request can renew the sign-in, and on Windows two Kimis don't wait for each other with that. A start also counts prompts that still wait as failed.
/// So there is one Kimi for an account at a time. Its token and its program are only in memory, and what was started ends with OmniGraft.</summary>
public sealed partial class KimiPages : IDisposable
{
    private static string Two => Phrase.Of("Two at once can each renew the sign-in, and the account could then be signed out.");

    private readonly AccountStore store;
    private readonly Func<string> command;
    private readonly Func<string, string?> whyBusy;
    private readonly Lock gate = new();
    private readonly Dictionary<string, Page> pages = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> starting = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource closing = new();

    /// Its first start sorts all conversations of the account, which can take long.
    internal TimeSpan ToStart { get; set; } = TimeSpan.FromSeconds(60);
    /// For what Kimi still writes when it is asked to end.
    internal TimeSpan ToEnd { get; init; } = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ToArrive = TimeSpan.FromSeconds(60);

    /// Raised on any thread when a page is on or off, also when Kimi ended by itself.
    public event Action? Changed;

    public KimiPages(AccountStore store) : this(store, () => Apps.Cli(Provider.Kimi)) { }

    /// <param name="whyBusy">Why nothing may start for this folder now, or null.</param>
    internal KimiPages(AccountStore store, Func<string> command, Func<string, string?>? whyBusy = null) =>
        (this.store, this.command, this.whyBusy) = (store, command, whyBusy ?? (folder => new RunningCommands.OneLook().Why(folder)));

    /// The sign-in that was already on this PC is also used by Kimi's desktop app and by editors, and nobody can tell whether one of them is open.
    /// That one has no folder of its own here.
    public static bool Fits(Account account) => account is { Provider: Provider.Kimi, LimitsOnly: false, HomeDir: not null };

    public bool IsOn(Account account) => Fits(account) && Of(account) is not null;

    private Page? Of(Account account) { lock (gate) return pages.GetValueOrDefault(Files.Full(account.HomeDir!)); }

    /// For whatever else would start a Kimi as this account.
    /// <param name="instead">What to do and why, when it isn't to start a Kimi.</param>
    public void RefuseIfOn(Account account, string? instead = null)
    {
        if (!Fits(account)) return;
        var home = Files.Full(account.HomeDir!);
        bool isOn, isStarting;
        lock (gate) (isOn, isStarting) = (pages.ContainsKey(home), starting.Contains(home));
        if (isOn) throw new GraftException($"{Phrase.Of("Kimi's web page of this account is on.")} {instead ?? $"{Phrase.Of("Stop it first.")} {Two}"}");
        if (isStarting) throw new GraftException(Phrase.Of("Kimi's web page of this account is just starting. Wait until it is on, then stop it."));
    }

    /// The web page takes no level: whoever opens it chooses there what Kimi may do. So an account that is held to less gets none, also with a level of a newer version.
    private static string? WhyNotAllowed(AccountStart chosen) =>
        chosen.Level.Length > 0 ? Phrase.Of("This account has a permission level under Terminal options, and Kimi's web page doesn't keep to it. Choose the first line under Permissions there, or open a terminal instead.")
        : CommandLine.Parse("x " + chosen.Options).Any(o => o.Split('=')[0].Equals("--plan", StringComparison.OrdinalIgnoreCase))
            ? Phrase.Of("This account has --plan under Terminal options, and Kimi's web page doesn't keep to it. Take it out there, or open a terminal instead.") : null;

    /// Starts it when it isn't on, and shows it.
    /// <param name="show">Opens an address in the person's browser.</param>
    public void Open(Account account, Action<string> show)
    {
        account.RefuseIfOnlyRead();
        if (!Fits(account)) throw new GraftException(Phrase.Of("Kimi's web page can be opened here only for accounts that you added in OmniGraft. For any other, type: kimi web"));
        // Its page would go on with the sign-in, and use up what the person wanted to spare.
        if (new ApiServices(store.Root).For(account, null) is { } service) throw new GraftException(Phrase.Of($"This account uses {service.Name}, and Kimi's web page can't. Go back to its own sign-in under Terminal options first."));
        var home = Files.Full(account.HomeDir!);
        Page? its;
        lock (gate)
        {
            RefuseWhileClosing();
            if (!pages.TryGetValue(home, out its) && !starting.Add(home)) throw new GraftException(Phrase.Of("Kimi's web page of this account is just starting."));
        }
        // It can have been chosen while the page is on.
        if (its is not null && WhyNotAllowed(new AccountStarts(store.Root).Look(account)) is { } why) throw new GraftException($"{why} {Phrase.Of("Stop this page first.")}");
        if (its is null)
        {
            try
            {
                its = Start(account, home);
                bool isLate;
                lock (gate) if (!(isLate = closing.IsCancellationRequested)) pages[home] = its;
                if (isLate) { its.End(ToEnd); RefuseWhileClosing(); }
            }
            finally { lock (gate) starting.Remove(home); }
            its.WhenEnded(() => Forget(home, its));
            Changed?.Invoke();
        }
        its.Show(show);
    }

    private void RefuseWhileClosing() { if (closing.IsCancellationRequested) throw new GraftException(Phrase.Of("OmniGraft is ending, so nothing was started.")); }

    private Page Start(Account account, string home)
    {
        var chosen = new AccountStarts(store.Root).Load(account);
        if (WhyNotAllowed(chosen) is { } why) throw new GraftException(why);
        if (whyBusy(home) is { } busy) throw new GraftException($"{busy} {Two}");
        Launcher.Prepare(account, store);
        store.RefuseToOpen(account);
        var usual = PortOf(home);
        var plan = Launcher.CliPlan(account, command(), ["web", "--json", "--no-open", "--host", "127.0.0.1", "--port", OnThisPc.IsFree(usual) ? $"{usual}" : "0"]);
        var start = Launcher.StartInfo(plan);
        foreach (var (name, value) in chosen.Variables)
            if (value is not null && StartVariables.Problem(name, Provider.Kimi) is null) start.Environment[name] = value;
        if (chosen.Folder.Length > 0 && StartFolder.Problem(chosen.Folder) is null) start.WorkingDirectory = chosen.Folder;
        // An update that waits would go on as another program, which OmniGraft hasn't started itself.
        start.Environment["KIMI_CODE_NO_AUTO_UPDATE"] = "1";
        start.CreateNoWindow = true;
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.StandardOutputEncoding = start.StandardErrorEncoding = new UTF8Encoding(false);
        return Page.Start(start, ToStart, ToEnd, closing.Token);
    }

    /// The same for an account each time, as a browser keeps what a page remembers by its port. Kimi's usual one would be that of another account the next day.
    internal static int PortOf(string home) => 20_000 + (int)(BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(Files.Full(home).ToUpperInvariant()))) % 20_000);

    /// The line that says it is ready, or null when this isn't exactly it.
    internal static (int Port, string Token)? Ready(string line)
    {
        try
        {
            using var read = JsonDocument.Parse(line);
            return read.RootElement is { ValueKind: JsonValueKind.Object } its && its.Field("origin").Text() is { } origin && its.Field("token").Text() is { } token
                && Origin().Match(origin) is { Success: true } at && int.Parse(at.Groups[1].Value) is > 0 and <= 65_535 and var port && Token().IsMatch(token) ? (port, token) : null;
        }
        catch (JsonException) { return null; }
    }

    private void Forget(string home, Page its)
    {
        bool wasOn;
        lock (gate) wasOn = pages.GetValueOrDefault(home) == its && pages.Remove(home);
        its.Dispose();
        if (wasOn) Changed?.Invoke();
    }

    /// Asks Kimi to end, and ends it when it doesn't. Only the program that was started here.
    public void Stop(Account account)
    {
        if (!Fits(account) || Of(account) is not { } its) return;
        var left = its.End(ToEnd);
        Forget(Files.Full(account.HomeDir!), its);
        if (left is not null) throw new GraftException(Phrase.Of($"Kimi's web page was stopped, but Windows didn't let OmniGraft end {left}, which Kimi had started. End it in Task Manager."));
    }

    /// Before OmniGraft ends. Nothing starts any more after this.
    public void StopAll()
    {
        List<KeyValuePair<string, Page>> all;
        lock (gate) { closing.Cancel(); all = [.. pages]; }
        Task.WaitAll([.. all.Select(p => Task.Run(() => { p.Value.End(ToEnd); Forget(p.Key, p.Value); }))]);
    }

    public bool AnyOn { get { lock (gate) return pages.Count > 0 || starting.Count > 0; } }

    /// What Windows does when OmniGraft is gone without a word.
    internal void LetGo() { lock (gate) foreach (var page in pages.Values) page.LetGo(); }

    public void Dispose() => StopAll();

    /// <summary>One that was started here. It holds on to the program itself, so its number can't become that of another one.</summary>
    private sealed class Page : IDisposable
    {
        private readonly Process process;
        private readonly nint job;
        private readonly Lock gate = new();
        private (int Port, string Token)? at;
        private OneTimeAddress? leads;
        private bool isLetGo;

        private Page(Process process)
        {
            this.process = process;
            job = CreateJobObject(0, 0);
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION in a 64-bit Windows. It ends with our last handle, as when OmniGraft crashes. What Kimi starts isn't held, as the page can open an editor. So a command of its agent can go on then.
            var limits = new byte[144];
            BitConverter.TryWriteBytes(limits.AsSpan(16), 0x2000 | 0x1000); // KILL_ON_JOB_CLOSE, SILENT_BREAKAWAY_OK
            IsHeld = job != 0 && SetInformationJobObject(job, 9, limits, limits.Length) && AssignProcessToJobObject(job, process.SafeHandle);
        }

        private bool IsHeld { get; }

        public static Page Start(ProcessStartInfo start, TimeSpan toStart, TimeSpan toEnd, CancellationToken cancel)
        {
            var its = new Page(Launcher.Start(start));
            try
            {
                its.Await(toStart, cancel);
                return its;
            }
            catch
            {
                its.End(toEnd);
                its.Dispose();
                throw;
            }
        }

        private void Await(TimeSpan toStart, CancellationToken cancel)
        {
            process.StandardInput.Close();
            // What it says there can name a person or a folder, so only this one thing is looked for. Left unread, a full pipe would stop it.
            var isOld = false;
            var errors = Task.Run(async () => { while (await process.StandardError.ReadLineAsync(CancellationToken.None) is { } line) isOld |= line.Contains("unknown option", StringComparison.OrdinalIgnoreCase); }, CancellationToken.None);
            if (!IsHeld && !process.HasExited) throw Unsure();
            using var late = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            late.CancelAfter(toStart);
            try { at = Task.Run(() => ReadyAsync(late.Token), CancellationToken.None).GetAwaiter().GetResult(); }
            catch (OperationCanceledException)
            {
                throw new GraftException(cancel.IsCancellationRequested ? Phrase.Of("OmniGraft is ending, so nothing was started.") : Phrase.Of("Kimi's web page took too long to start, so it was stopped. Try again."));
            }
            if (at is null)
            {
                errors.Wait(TimeSpan.FromSeconds(2), CancellationToken.None);
                throw new GraftException(isOld ? Phrase.Of("This Kimi Code is too old for that. Its web page can be opened from version 2.7 on, so update the kimi command first.")
                    : Phrase.Of("Kimi's web page didn't start. Open this account in a terminal to see what Kimi says."));
            }
            if (!IsOnlyHere(process.Id, at.Value.Port)) throw Unsure();
            _ = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
        }

        private static GraftException Unsure() => new(Phrase.Of("Kimi's web page didn't start as expected, so it was stopped. Try again in a moment."));

        private async Task<(int, string)?> ReadyAsync(CancellationToken cancel)
        {
            for (var lines = 0; lines < 50 && await process.StandardOutput.ReadLineAsync(cancel) is { } line; lines++)
                if (Ready(line) is { } its) return its;
            return null;
        }

        /// Kimi's line says 127.0.0.1 also when it listens for the whole network, so Windows is asked. It is asked too whether it is the program that was started.
        private static bool IsOnlyHere(int process, int port) => new ProgramTable().Net() is { } net && net.Ports.TryGetValue(process, out var its) && its.Contains(port)
            && IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(l => l.Port == port).All(l => l.Address.Equals(IPAddress.Loopback));

        public void Show(Action<string> show)
        {
            var (port, token) = at!.Value;
            var next = new OneTimeAddress($"http://127.0.0.1:{port}/#token={token}", ToArrive);
            lock (gate) { leads?.Dispose(); leads = next; }
            try { show(next.Address); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                next.Dispose();
                throw new GraftException(Phrase.Of("Kimi's web page is on, but the browser couldn't be opened. Choose a default browser in Windows and try again."));
            }
        }

        public void WhenEnded(Action then) => process.WaitForExitAsync().ContinueWith(_ => then(), TaskScheduler.Default);

        /// The name of a program that it started and that Windows doesn't let us end, or null.
        public string? End(TimeSpan wait)
        {
            try
            {
                if (at is { } its) OnThisPc.Post(its.Port, "/api/v1/shutdown", its.Token, TimeSpan.FromSeconds(3));
                if (at is null || !process.WaitForExit(wait)) return EndAll();
                process.WaitForExit(TimeSpan.FromSeconds(3));
            }
            // It has just ended.
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return null;
        }

        /// <summary>With what it started, as nobody would see or stop a command of its agent that goes on. What has a window stays, such as an editor with work in it.</summary>
        /// <remarks>Process.Kill for a whole tree looks for the others only after the first has ended. Node takes its own shells along by then, and what those started isn't found any more.</remarks>
        private string? EndAll()
        {
            var table = new ProgramTable();
            // Held on to, so that no number can become that of another program meanwhile.
            var held = new Dictionary<ProgramId, (string Name, IHeldProgram Its)>();
            List<ProgramNow> closed = [];
            try
            {
                List<ProgramId> found = [new(process.Id, Running.StartOf(process))];
                for (var (round, at) = (0, 0); round < 5; round++, at = 0)
                {
                    var (all, seen, before) = (table.All(), table.WithWindow(), found.Count);
                    for (; at < found.Count; at++)
                        foreach (var its in all.Where(p => p.Parent == found[at].Number && p.Id.Started >= found[at].Started && !found.Contains(p.Id) && !seen.Contains(p.Id.Number)))
                        {
                            if (table.Hold(its.Id) is { } hold) { held[its.Id] = (its.Name, hold); found.Add(its.Id); }
                            else if (!closed.Contains(its)) closed.Add(its);
                        }
                    // The first look came before anything ended, and one that finds nothing more is the last.
                    if (round > 0 && found.Count == before) break;
                    if (round == 0) process.Kill();
                    foreach (var (_, its) in held.Values) its.End();
                }
                process.WaitForExit(TimeSpan.FromSeconds(3));
                return held.Values.FirstOrDefault(h => !h.Its.HasEnded(TimeSpan.FromSeconds(3))).Name
                    ?? (closed.Count == 0 ? null : table.All().FirstOrDefault(p => closed.Any(c => c.Id == p.Id))?.Name);
            }
            finally { foreach (var (_, its) in held.Values) its.Dispose(); }
        }

        public void LetGo()
        {
            lock (gate)
            {
                if (isLetGo) return;
                isLetGo = true;
                leads?.Dispose();
                if (job != 0) CloseHandle(job);
            }
        }

        /// The process stays held, as somebody can still be waiting for its end.
        public void Dispose() => LetGo();
    }

    [GeneratedRegex(@"^http://127\.0\.0\.1:([0-9]{1,5})/?\z")] private static partial Regex Origin();
    [GeneratedRegex(@"^[A-Za-z0-9_-]{20,200}\z")] private static partial Regex Token();

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW")] private static extern nint CreateJobObject(nint attributes, nint name);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetInformationJobObject(nint job, int kind, byte[] about, int size);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AssignProcessToJobObject(nint job, SafeHandle process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
