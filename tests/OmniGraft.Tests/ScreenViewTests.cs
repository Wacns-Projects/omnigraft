using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The full-screen view at work, in a terminal that only a test sees.
public sealed class ScreenViewTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public ScreenViewTests() => SettingsView.Patience = TimeSpan.FromSeconds(2);
    public void Dispose() => Files.DeleteTree(root);

    private sealed class Fake : ITerminal
    {
        public readonly Queue<ConsoleKeyInfo> Keys = new();
        public readonly StringBuilder Written = new();
        public (int, int) Size { get; set; } = (80, 24);
        public bool HasKey => Keys.Count > 0;
        public ConsoleKeyInfo ReadKey() => Keys.Dequeue();
        public void Write(string text) => Written.Append(text);
        public void Press(string keys) { foreach (var key in keys) Keys.Enqueue(new(key, key == '\r' ? ConsoleKey.Enter : 0, false, false, false)); }
    }

    private static readonly Account Work = new() { Provider = Provider.Claude, Name = "Work", DataDir = @"C:\x\work", HomeDir = @"C:\x\work\home" };

    private static async Task Until(Func<bool> isSo, string what)
    {
        for (var waited = Stopwatch.StartNew(); !isSo(); await Task.Delay(20)) Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), what);
    }

    [Fact]
    public async Task What_was_asked_for_is_done_and_its_answer_shown()
    {
        var (terminal, done, byHand) = (new Fake(), new List<ScreenWork>(), 0);
        var sources = new ScreenSources(() => [], () => [new(Work, false)], (whom, hand) =>
        {
            if (hand) byHand++;
            return Task.FromResult<IReadOnlyList<WatchedLimits>>([.. whom.Select(a => new WatchedLimits(a, new(DateTimeOffset.UtcNow, [new("Weekly", 40, null)]), null))]);
        }, work => { lock (done) done.Add(work); return Task.FromResult(work.IsSure ? new Outcome("It is done.") : new("", Question: "Is that right?", Next: work)); });
        var view = ScreenView.ShowAsync(terminal, new(), sources, default);
        await Until(() => terminal.Written.ToString().Contains("40%"), "limits");
        terminal.Press("o");
        await Until(() => terminal.Written.ToString().Contains("Is that right?"), "question");
        terminal.Press("y");
        await Until(() => terminal.Written.ToString().Contains("It is done."), "answer");
        Assert.Equal([new(Do.Open, Work), new(Do.Open, Work, IsSure: true)], done);
        terminal.Press("r");
        await Until(() => terminal.Written.ToString().Contains("The limits were read again."), "limits again");
        Assert.Equal(1, byHand);
        // Another size is drawn anew.
        terminal.Written.Clear();
        terminal.Size = (100, 30);
        await Until(() => terminal.Written.ToString().StartsWith("\e[2J"), "size");
        // What is pasted behind the first line isn't taken for keys.
        terminal.Press("aclaude x\rq");
        await Until(() => { lock (done) return done.Count == 3; }, "add");
        await Task.Delay(200);
        Assert.False(view.IsCompleted);
        terminal.Press("nq");
        Assert.Equal(new(), await view.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Theory]
    // Nobody read anything for whoever is signed in now.
    [InlineData("nothing", true)]
    // Their own last reading is from before.
    [InlineData("older", true)]
    // One that can't be told whose it is goes with the email.
    [InlineData("nothing", false)]
    public async Task After_somebody_else_signed_in_the_limits_of_before_are_gone_at_once(string theirs, bool isKept)
    {
        var (terminal, now, looks, isOther) = (new Fake(), DateTimeOffset.UtcNow, 0, false);
        LastReading Made(int used, int hours) => new(now.AddHours(-hours), [new("Weekly", used, null)]);
        var sources = new ScreenSources(() => [], () => [new(Work, false, isOther ? "b@example.com" : "a@example.com", isOther ? theirs == "older" ? Made(77, 1) : null : isKept ? Made(40, 0) : null)], (whom, _) =>
        {
            looks++;
            return isOther ? new TaskCompletionSource<IReadOnlyList<WatchedLimits>>().Task : Task.FromResult<IReadOnlyList<WatchedLimits>>([.. whom.Select(a => new WatchedLimits(a, Made(40, 0), null) { IsKept = isKept })]);
        }, _ => Task.FromResult(new Outcome("Done.")));
        var view = ScreenView.ShowAsync(terminal, new(), sources, default);
        await Until(() => terminal.Written.ToString().Contains("40%"), "limits");
        // It stays while the same person is signed in. Each piece of work has the accounts looked at anew.
        terminal.Written.Clear();
        terminal.Press("o");
        await Until(() => terminal.Written.ToString().Contains("Done."), "work");
        await Task.Delay(300);
        Assert.Contains("40%", terminal.Written.ToString().Split("\e[H")[^1]);
        Assert.Equal(1, looks);
        isOther = true;
        terminal.Press("o");
        await Until(() => terminal.Written.ToString().Split("\e[H")[^1] is var last && last.Contains("b@example.com"), "the other email");
        var shown = terminal.Written.ToString().Split("\e[H")[^1];
        Assert.DoesNotContain("40%", shown);
        Assert.Equal(theirs == "older", shown.Contains("77%"));
        // They are read for the new one without waiting for the next round.
        await Until(() => looks == 2, "the next look");
        terminal.Press("q");
        await view.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task After_asking_for_an_update_it_makes_room()
    {
        var terminal = new Fake();
        terminal.Press("u");
        Assert.Equal(new("OmniGraft installs it."), await ScreenView.ShowAsync(terminal, new(), new(() => [], () => [], (_, _) => Task.FromResult<IReadOnlyList<WatchedLimits>>([]), _ => Task.FromResult(new Outcome("OmniGraft installs it.", Ends: true))), default).WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task What_is_under_way_at_the_end_is_not_dropped()
    {
        foreach (var isStopped in new[] { false, true })
        {
            var (terminal, work, isAsked) = (new Fake(), new TaskCompletionSource<Outcome>(), false);
            using var stop = new CancellationTokenSource();
            var view = ScreenView.ShowAsync(terminal, new(), new(() => [], () => [], (_, _) => Task.FromResult<IReadOnlyList<WatchedLimits>>([]), _ => { isAsked = true; return work.Task; }), stop.Token);
            terminal.Press("u");
            await Until(() => isAsked, "work");
            if (isStopped) stop.Cancel(); else terminal.Press("q");
            Assert.Same(work.Task, (await view.WaitAsync(TimeSpan.FromSeconds(20))).Unfinished);
        }
    }

    [Fact]
    public async Task The_same_rules_as_for_the_commands()
    {
        File.WriteAllText(Path.Combine(root, "settings.json"), """{ "Theme": "Dark", "Later": 1 }""");
        var worker = new ScreenWorker(root, "1.2.3", a => a.Name, null);
        var store = new AccountStore(root);
        async Task<string> Does(ScreenWork work, bool isProblem = false) { var its = await worker.DoAsync(work); Assert.True(isProblem == its.IsProblem, its.Say); return its.Say; }

        Assert.StartsWith("Added One.", await Does(new(Do.Add, Text: "claude One")));
        await Does(new(Do.Add, Text: "claude  Two"));
        await Does(new(Do.Add, Text: "claude"), isProblem: true);
        await Does(new(Do.Add, Text: "nothing Three"), isProblem: true);
        Account Its(string name) => store.Find(Provider.Claude, name);
        Assert.Equal("It is the first already, after the default account.", await Does(new(Do.MoveUp, Its("One"))));
        Assert.Equal("Two is now number 1 of 2 in your own order.", await Does(new(Do.MoveUp, Its("Two"))));
        Assert.Equal(["Two", "One"], store.All().Where(a => a is { Provider: Provider.Claude, IsDefault: false }).Select(a => a.Name));
        await Does(new(Do.Tags, Its("One"), "red, blue"));
        await Does(new(Do.Note, Its("One"), "-20% until March"));
        Assert.Equal(("red blue", "-20% until March"), (string.Join(" ", Its("One").Tags), Its("One").Note));
        await Does(new(Do.Note, Its("One")));
        Assert.Null(Its("One").Note);
        await Does(new(Do.Rename, Its("One"), "Three"));
        Assert.Equal("Three", Its("Three").Name);
        await Does(new(Do.Rename, Its("Three"), "Two"), isProblem: true);

        Assert.Equal("Theme: dark -> light.", await Does(new(Do.Set, Text: "theme", Value: "light")));
        var saved = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "settings.json")))!.AsObject();
        Assert.Equal(("Light", 1), (saved["Theme"]!.GetValue<string>(), saved["Later"]!.GetValue<int>()));
    }

    /// Such as one that was renamed in the window, whose name another one has since.
    [Theory]
    [InlineData(nameof(Do.Open))] [InlineData(nameof(Do.Close))] [InlineData(nameof(Do.Web))] [InlineData(nameof(Do.Rename))] [InlineData(nameof(Do.Tags))] [InlineData(nameof(Do.Note))] [InlineData(nameof(Do.MoveUp))]
    public async Task Another_account_with_the_name_is_left_alone(string what)
    {
        var store = new AccountStore(root);
        store.Add(Provider.Claude, "First");
        var now = store.Add(Provider.Claude, "Work");
        var before = File.ReadAllText(Path.Combine(root, "accounts.json"));
        var its = await new ScreenWorker(root, "1.2.3", a => a.Name, null).DoAsync(new(Enum.Parse<Do>(what), now with { Created = now.Created.AddDays(-1) }, "new"));
        Assert.Equal(("'Work' is another account now. Nothing was changed.", true), (its.Say, its.IsProblem));
        Assert.Equal(before, File.ReadAllText(Path.Combine(root, "accounts.json")));
    }

    [Fact]
    public async Task A_question_before_opening_names_the_account()
    {
        var work = new AccountStore(root).Add(Provider.Claude, "Work");
        var its = await new ScreenWorker(root, "1.2.3", a => $"Claude ({a.Name})", null) { SharesChats = (_, _) => true }.DoAsync(new(Do.Open, work));
        Assert.StartsWith("Open Claude (Work)? ", its.Question);
        Assert.Equal(Do.Open, its.Next?.Do);
    }

    [Fact]
    public void Entries_with_one_sign_in_are_found()
    {
        var store = new AccountStore(root);
        foreach (var (name, login) in new[] { ("One", "made-up"), ("Two", "made-up"), ("Three", "another") })
            File.WriteAllText(Path.Combine(store.Add(Provider.Claude, name).HomeDir!, ".credentials.json"), $$$"""{"claudeAiOauth":{"accessToken":"{{{login}}}","expiresAt":{{{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds()}}}}}""");
        var all = ScreenView.Find(store, new(root));
        string With(string name) => string.Join(",", all.Single(a => a.Account.Name == name).SharesWith.Select(a => a.Name));
        Assert.Equal(("Two", "One", ""), (With("One"), With("Two"), With("Three")));
    }

    /// The real program in a real console without a window, offline and with a folder of its own.
    [Theory]
    [InlineData("q")]
    [InlineData("\u0003")]
    public async Task The_terminal_is_as_before_after_the_end(string key)
    {
        File.WriteAllText(Path.Combine(root, "settings.json"), """{ "Offline": true }""");
        using var console = new PseudoConsole($"\"{Path.Combine(AppContext.BaseDirectory, "omnigraft.exe")}\" screen", root, 80, 24);
        await Until(() => console.Text.Contains("LOWEST LIMIT"), "the list: " + console.Text);
        Assert.Contains("\e[?1049h", console.Text);
        console.Resize(100, 30);
        await console.Write(key);
        await Until(() => console.HasEnded, "the end: " + console.Text);
        await Until(() => console.Text.Contains("\e[?1049l"), "the way back: " + console.Text);
        Assert.Equal(0, console.ExitCode);
        // A console can hand it over a moment after the rest.
        await Until(() => console.Text.LastIndexOf("\e[?25h") > console.Text.LastIndexOf("\e[?25l"), "the cursor");
    }

    [Fact]
    public async Task It_ends_with_its_window()
    {
        File.WriteAllText(Path.Combine(root, "settings.json"), """{ "Offline": true }""");
        using var console = new PseudoConsole($"\"{Path.Combine(AppContext.BaseDirectory, "omnigraft.exe")}\" screen", root, 80, 24);
        await Until(() => console.Text.Contains("LOWEST LIMIT"), "the list: " + console.Text);
        _ = Task.Run(console.CloseWindow);
        await Until(() => console.HasEnded, "the end");
    }

    [Fact]
    public async Task In_a_file_it_is_refused_with_the_way_that_works()
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), "screen") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true };
        start.Environment["OMNIGRAFT_HOME"] = root;
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var (said, error) = (process.StandardOutput.ReadToEndAsync(), await process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        Assert.Equal((1, ""), (process.ExitCode, await said));
        Assert.Contains("omnigraft list", error);
    }

    /// A console that a program can hold: https://learn.microsoft.com/windows/console/creating-a-pseudoconsole-session
    private sealed class PseudoConsole : IDisposable
    {
        private readonly nint console;
        private readonly SafeProcessHandle process;
        private readonly FileStream keys;
        private readonly StringBuilder text = new();
        private int isClosed;

        public string Text { get { lock (text) return text.ToString(); } }
        public bool HasEnded => WaitForSingleObject(process, 0) == 0;
        public int ExitCode => GetExitCodeProcess(process, out var code) ? code : throw new Win32Exception();
        public Task Write(string typed) { keys.Write(Encoding.UTF8.GetBytes(typed)); keys.Flush(); return Task.CompletedTask; }
        public void Resize(short width, short height) => Marshal.ThrowExceptionForHR(ResizePseudoConsole(console, new() { X = width, Y = height }));
        public void CloseWindow() { if (Interlocked.Exchange(ref isClosed, 1) == 0) ClosePseudoConsole(console); }

        public PseudoConsole(string command, string home, short width, short height)
        {
            if (!CreatePipe(out var itsKeys, out var toKeys, 0, 0) || !CreatePipe(out var fromScreen, out var itsScreen, 0, 0)) throw new Win32Exception();
            Marshal.ThrowExceptionForHR(CreatePseudoConsole(new() { X = width, Y = height }, itsKeys, itsScreen, 0, out console));
            itsKeys.Dispose();
            itsScreen.Dispose();
            keys = new(toKeys, FileAccess.Write, 1);
            var screen = new FileStream(fromScreen, FileAccess.Read, 1);
            _ = Task.Run(() =>
            {
                var (part, decoder) = (new byte[4096], new UTF8Encoding(false).GetDecoder());
                var signs = new char[4096];
                try { while (screen.Read(part) is > 0 and var read) { var count = decoder.GetChars(part, 0, read, signs, 0); lock (text) text.Append(signs, 0, count); } }
                catch (IOException) { }
                screen.Dispose();
            });

            nint size = 0;
            InitializeProcThreadAttributeList(0, 1, 0, ref size);
            var attributes = Marshal.AllocHGlobal(size);
            var environment = Marshal.StringToHGlobalUni(string.Concat(Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                .Where(v => !"OMNIGRAFT_HOME".Equals((string)v.Key, StringComparison.OrdinalIgnoreCase)).Select(v => $"{v.Key}={v.Value}\0")) + $"OMNIGRAFT_HOME={home}\0\0");
            try
            {
                if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size) || !UpdateProcThreadAttribute(attributes, 0, 0x20016, console, nint.Size, 0, 0)) throw new Win32Exception();
                // Without the flag and with no handles, it would get those of the test, which aren't a console.
                var start = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), Flags = 0x100, Attributes = attributes };
                if (!CreateProcessW(null, new StringBuilder(command), 0, 0, false, 0x80000 | 0x400, environment, null, ref start, out var its)) throw new Win32Exception();
                CloseHandle(its.Thread);
                process = new(its.Process, true);
            }
            finally { Marshal.FreeHGlobal(attributes); Marshal.FreeHGlobal(environment); }
        }

        public void Dispose()
        {
            if (!HasEnded) TerminateProcess(process, 1);
            CloseWindow();
            keys.Dispose();
            WaitForSingleObject(process, 5000);
            process.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)] private struct Coord { public short X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInformation { public nint Process, Thread; public int ProcessId, ThreadId; }
        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInfoEx
        {
            public int Size; public nint Reserved, Desktop, Title; public int X, Y, Width, Height, Columns, Rows, Fill, Flags; public short Show, More; public nint Rest, In, Out, Error, Attributes;
        }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, nint security, int size);
        [DllImport("kernel32.dll")] private static extern int CreatePseudoConsole(Coord size, SafeFileHandle input, SafeFileHandle output, int flags, out nint console);
        [DllImport("kernel32.dll")] private static extern int ResizePseudoConsole(nint console, Coord size);
        [DllImport("kernel32.dll")] private static extern void ClosePseudoConsole(nint console);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(nint list, int flags, nint attribute, nint value, nint size, nint before, nint returned);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessW(string? program, StringBuilder command, nint process, nint thread, bool inherit, int flags, nint environment, string? folder, ref StartupInfoEx start, out ProcessInformation made);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
        [DllImport("kernel32.dll")] private static extern int WaitForSingleObject(SafeProcessHandle process, int wait);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(SafeProcessHandle process, out int code);
        [DllImport("kernel32.dll")] private static extern bool TerminateProcess(SafeProcessHandle process, int code);
    }
}
