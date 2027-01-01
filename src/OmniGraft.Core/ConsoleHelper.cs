using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace OmniGraft.Core;

/// <summary>What stands behind a program's console. None is only said when Windows says so itself.</summary>
internal enum ConsoleState { None, WithoutWindow, WithWindow }

/// <summary>Asks about the consoles of other programs: the title and the window. A program has to join a console for that, and Windows ends
/// all that are in one when its terminal is closed. So a process of our own does it, "omnigraft consoles", which can end without harm.</summary>
/// <param name="program">The full path of omnigraft.exe.</param>
public sealed class ConsoleHelper(string program) : IDisposable
{
    /// What the helper is started with.
    public const string Command = "consoles";
    private static readonly TimeSpan Unused = TimeSpan.FromMinutes(1);
    /// A PC with much to do needs longer for the first answer.
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(3);
    private const string Nothing = "-", NoConsole = "none", Pipes = "pipes ";

    /// The one this program uses, if it has one.
    public static ConsoleHelper? Shared { get; set; }

    private readonly Lock asking = new();
    private Process? helper;
    private int resting;

    /// The window can be one that isn't shown. Null when the program has no console, or none that we may join.
    public (nint Window, string Title)? Ask(int process) => Said(process) is { } said ? Read(said) : null;

    /// Null when it can't be told.
    internal ConsoleState? StateOf(int process) => Said(process) is not { } said ? null : StateIn(said);
    internal static ConsoleState? StateIn(string said) => said == NoConsole ? ConsoleState.None : Read(said) is not { } its ? null : its.Window == 0 ? ConsoleState.WithoutWindow : ConsoleState.WithWindow;

    /// Who is at the other end of a program's pipes, 0 for one that can't be told. Null when it can't be told at all.
    internal IReadOnlyList<int>? PipeEnds(int process) => Said(process, Pipes) is { } said ? EndsIn(said) : null;
    internal static IReadOnlyList<int>? EndsIn(string said) =>
        said.StartsWith(Pipes, StringComparison.Ordinal) && said[Pipes.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries) is var all && all.All(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out _)) ? [.. all.Select(n => int.Parse(n, CultureInfo.InvariantCulture))] : null;

    private string? Said(int process, string what = "")
    {
        lock (asking)
        {
            if (resting > 0) return null;
            // It may have ended with the last terminal, or because it wasn't used.
            for (var tries = 0; tries < 2; tries++)
                try
                {
                    if (helper is null or { HasExited: true }) Start();
                    helper!.StandardInput.WriteLine(what + process.ToString(CultureInfo.InvariantCulture));
                    using var limit = new CancellationTokenSource(Patience);
                    if (helper.StandardOutput.ReadLineAsync(limit.Token).AsTask().GetAwaiter().GetResult() is { } said) return said;
                    End();
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException or Win32Exception) { End(); }
        }
        return null;
    }

    internal static (nint Window, string Title)? Read(string said) =>
        said.Split('\t', 2) is [var window, var title] && long.TryParse(window, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? ((nint)number, title) : null;

    internal bool IsRunning => helper is { HasExited: false };

    /// Ends the helper, and asks nothing for as long as this is held. It runs from the program's folder, so an update would take it for a command of the person.
    public IDisposable Rest() => new Resting(this);

    private sealed class Resting : IDisposable
    {
        private ConsoleHelper? its;
        public Resting(ConsoleHelper helper)
        {
            its = helper;
            lock (helper.asking) { helper.resting++; helper.End(); }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref its, null) is { } helper) lock (helper.asking) helper.resting--;
        }
    }

    private void Start()
    {
        End();
        var utf8 = new UTF8Encoding(false);
        helper = Process.Start(new ProcessStartInfo(program, [Command])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = utf8, StandardOutputEncoding = utf8,
            WorkingDirectory = Path.GetDirectoryName(program),
        });
        helper!.StandardInput.AutoFlush = true;
    }

    private void End()
    {
        if (helper is not { } old) return;
        helper = null;
        // It ends by itself when nobody can ask it any more. One that hangs doesn't.
        try { if (!old.HasExited) old.Kill(); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        old.Dispose();
    }

    public void Dispose() { lock (asking) End(); }

    /// The helper itself: one number of a process on each line, with a word before it for its pipes, and one line in answer. It ends with the program that asks, or when it isn't used.
    public static async Task ServeAsync(Stream input, Stream output)
    {
        using var questions = new StreamReader(input, new UTF8Encoding(false));
        await using var answers = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true };
        SetConsoleCtrlHandler(Stays, true);
        FreeConsole();
        try
        {
            while (await questions.ReadLineAsync().WaitAsync(Unused) is { } line)
                if (line.StartsWith(Pipes, StringComparison.Ordinal)) await answers.WriteLineAsync(int.TryParse(line[Pipes.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var its) && Core.PipeEnds.Of(its) is { } ends ? Pipes + string.Join(' ', ends) : Nothing);
                else
                await answers.WriteLineAsync(int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var process) ? Look(process) : Nothing);
        }
        catch (Exception e) when (e is TimeoutException or IOException) { }
    }

    private static string Look(int process)
    {
        if (process <= 0) return Nothing;
        if (!AttachConsole(process)) return Marshal.GetLastPInvokeError() == 6 ? NoConsole : Nothing; // ERROR_INVALID_HANDLE
        try
        {
            var title = new char[2048];
            var length = Math.Min(GetConsoleTitle(title, title.Length), title.Length - 1);
            var words = new string(title, 0, (int)length);
            var window = GetConsoleWindow();
            // Never 0 when there is one, as that says that nobody can see it.
            return $"{(long)(GetAncestor(window, 3) is var root and not 0 ? root : window)}\t{string.Concat(words.Select(c => char.IsControl(c) ? ' ' : c))}"; // GA_ROOTOWNER
        }
        finally { FreeConsole(); }
    }

    private delegate bool ConsoleEvent(uint what);
    // Ctrl+C there isn't meant for us.
    private static readonly ConsoleEvent Stays = what => what < 2; // CTRL_C_EVENT, CTRL_BREAK_EVENT
    [DllImport("kernel32.dll")] private static extern bool SetConsoleCtrlHandler(ConsoleEvent handler, bool add);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(int process);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern nint GetConsoleWindow();
    [DllImport("kernel32.dll", EntryPoint = "GetConsoleTitleW", CharSet = CharSet.Unicode)] private static extern uint GetConsoleTitle([Out] char[] title, int size);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
}
