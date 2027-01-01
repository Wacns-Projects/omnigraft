using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Win32.SafeHandles;

namespace OmniGraft.Core;

/// <summary>A program that runs in a terminal of our own. Used from any thread.</summary>
public interface ITerminalRun
{
    /// What the person typed, as the terminal sends it.
    void Write(string typed);
    void Resize(int columns, int rows);
    /// So many characters of what it said are on screen. Without that it pauses, so that a program that writes fast can't fill the memory.
    void Acknowledge(int characters);
    /// The exit code, once everything it said was handed on.
    Task<int> Ended { get; }
    /// Whether another program runs in it beside the first one.
    bool HasMore { get; }
    /// Whether that program runs in it.
    bool Has(int process);
    /// Ends it and the console programs that were started in it. Never throws.
    Task CloseAsync();
}

/// <summary>A console without a window, made by Windows itself (https://learn.microsoft.com/windows/console/creating-a-pseudoconsole-session), with the program in it.
/// The program is in a job from its first moment, so that nothing of it goes on unseen when OmniGraft ends, however it ends.</summary>
public sealed class PseudoTerminal : ITerminalRun
{
    /// More than this waits to be shown, so it pauses until there is less than the other.
    internal const int High = 100_000, Low = 10_000;
    /// How long a program has to end by itself after its console was closed. Windows gives it as long.
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(5);

    private readonly nint console, job;
    private readonly SafeProcessHandle process;
    private readonly int number;
    private readonly FileStream keys, screen;
    private readonly Channel<byte[]> typed = Channel.CreateUnbounded<byte[]>(new() { SingleReader = true });
    private readonly Action<string> said;
    private readonly int readSize;
    private readonly Lock gate = new();
    private readonly ManualResetEventSlim mayRead = new(true);
    private readonly TaskCompletionSource isAsked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int waiting;
    private bool isOver;
    private volatile bool isClosing;

    /// <param name="plan">The program with its full path, its words, folder and variables.</param>
    /// <param name="said">Gets what it says, on a thread of its own and in order.</param>
    public static PseudoTerminal Start(ProcessStartInfo plan, int columns, int rows, Action<string> said) => Start(plan, columns, rows, said, 16384);

    internal static PseudoTerminal Start(ProcessStartInfo plan, int columns, int rows, Action<string> said, int readSize)
    {
        if (!Path.IsPathFullyQualified(plan.FileName)) throw new ArgumentException("The whole path is needed.", nameof(plan));
        try { return new(plan, columns, rows, said, readSize); }
        catch (EntryPointNotFoundException) { throw new GraftException(Phrase.Of("A terminal in OmniGraft needs Windows 10 version 1809 or newer.")); }
        catch (Win32Exception e) { throw new GraftException(Phrase.Of("The terminal couldn’t be started.") + " " + e.Message); }
    }

    private PseudoTerminal(ProcessStartInfo plan, int columns, int rows, Action<string> said, int readSize)
    {
        (this.said, this.readSize) = (said, readSize);
        if (!CreatePipe(out var itsKeys, out var toKeys, 0, 0) || !CreatePipe(out var fromScreen, out var itsScreen, 0, 0)) throw new Win32Exception();
        var made = CreatePseudoConsole(SizeOf(columns, rows), itsKeys, itsScreen, 0, out console);
        itsKeys.Dispose();
        itsScreen.Dispose();
        (keys, screen) = (new(toKeys, FileAccess.Write, 1), new(fromScreen, FileAccess.Read, 1));
        if (made < 0) { keys.Dispose(); screen.Dispose(); throw new Win32Exception(made); }
        try
        {
            job = MakeJob();
            (process, number) = StartIn(plan);
        }
        catch
        {
            // With nobody at the other end, closing it can't wait for a reader.
            keys.Dispose();
            screen.Dispose();
            ClosePseudoConsole(console);
            if (job != 0) CloseHandle(job);
            throw;
        }
        var read = Task.Factory.StartNew(Read, TaskCreationOptions.LongRunning);
        _ = Task.Factory.StartNew(Type, TaskCreationOptions.LongRunning);
        Ended = Task.Run(() => FinishAsync(read));
    }

    public Task<int> Ended { get; }

    public void Write(string typed) => this.typed.Writer.TryWrite(Encoding.UTF8.GetBytes(typed));

    public void Resize(int columns, int rows) { lock (gate) if (!isOver) _ = ResizePseudoConsole(console, SizeOf(columns, rows)); }

    public void Acknowledge(int characters)
    {
        lock (gate)
        {
            waiting = Math.Max(0, waiting - Math.Max(0, characters));
            if (waiting < Low) mayRead.Set();
        }
    }

    public bool HasMore => Programs().Any(p => p != number);
    public bool Has(int process) => Programs().Contains(process);
    public Task CloseAsync() { isAsked.TrySetResult(); return Ended; }

    private static Coord SizeOf(int columns, int rows) => new() { X = (short)Math.Clamp(columns, 2, 1000), Y = (short)Math.Clamp(rows, 1, 1000) };

    private void Read()
    {
        // A sign of several bytes can come in two parts, and the decoder keeps the first.
        var (part, decoder) = (new byte[readSize], new UTF8Encoding(false).GetDecoder());
        var signs = new char[readSize + 4];
        try
        {
            while (screen.Read(part) is > 0 and var read)
            {
                // Windows waits with closing the console until all of it was read, also by nobody.
                if (isClosing) continue;
                if (decoder.GetChars(part, 0, read, signs, 0) is var count && count == 0) continue;
                lock (gate) { waiting += count; if (waiting >= High) mayRead.Reset(); }
                said(new(signs, 0, count));
                if (!isClosing) mayRead.Wait();
            }
        }
        catch (IOException) { }
    }

    /// On a thread of its own, as a program that doesn't read would hold up whoever writes.
    private void Type()
    {
        try
        {
            foreach (var part in Waiting()) { keys.Write(part); keys.Flush(); }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }

        IEnumerable<byte[]> Waiting()
        {
            while (typed.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                while (typed.Reader.TryRead(out var part)) yield return part;
        }
    }

    private async Task<int> FinishAsync(Task read)
    {
        using var ended = new ProcessEnd(process);
        var itself = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waits = ThreadPool.RegisterWaitForSingleObject(ended, (_, _) => itself.TrySetResult(), null, Timeout.Infinite, true);
        if (await Task.WhenAny(itself.Task, isAsked.Task).ConfigureAwait(false) == isAsked.Task) Discard();
        lock (gate) isOver = true;
        typed.Writer.TryComplete();
        // This alone ends the output: the console stays when its program is gone. It tells the programs in it, and on an older Windows waits for the reader, so never on its thread.
        var closes = Task.Factory.StartNew(() => ClosePseudoConsole(console), TaskCreationOptions.LongRunning);
        // What was said last is still handed on, unless it was closed or nobody takes it any more.
        while (!read.IsCompleted && !isClosing)
            if (await Task.WhenAny(read, isAsked.Task, Task.Delay(TimeSpan.FromMinutes(1))).ConfigureAwait(false) != read) Discard();
        await Within(itself.Task).ConfigureAwait(false);
        EndPrograms();
        await Within(itself.Task).ConfigureAwait(false);
        await Within(Task.WhenAll(read, closes)).ConfigureAwait(false);
        waits.Unregister(null);
        var code = GetExitCodeProcess(process, out var its) ? its : -1;
        keys.Dispose();
        screen.Dispose();
        lock (gate) { CloseHandle(job); isGone = true; }
        process.Dispose();
        return code;

        static Task Within(Task its) => Task.WhenAny(its, Task.Delay(Grace));
    }
    private bool isGone;

    private void Discard() { isClosing = true; mayRead.Set(); }

    /// The console programs that stayed. One with a window that was opened from here, such as the browser for a sign-in or an editor, is the person's own now, and so is what that started.
    private void EndPrograms()
    {
        if (Programs() is not { Count: > 0 } left) return;
        var parents = new ProgramTable().All().ToDictionary(p => p.Id.Number, p => p.Parent);
        var windowed = left.Where(p => p != number && IsWindowed(p)).ToHashSet();
        bool IsKept(int its)
        {
            for (var steps = 0; steps < 64 && its != number; steps++)
            {
                if (windowed.Contains(its)) return true;
                if (!parents.TryGetValue(its, out its) || !left.Contains(its)) return false;
            }
            return false;
        }
        if (left.Any(IsKept)) Limit(job, 0);
        foreach (var its in left.Where(p => !IsKept(p)))
        {
            var handle = OpenProcess(0x1 | 0x1000, false, its);
            if (handle == 0) continue;
            // Another program could have got its number meanwhile.
            if (IsProcessInJob(handle, job, out var isOurs) && isOurs) TerminateProcess(handle, 1);
            CloseHandle(handle);
        }
    }

    private static bool IsWindowed(int its)
    {
        try { using var process = Process.GetProcessById(its); return ProcessFile.Of(process) is { Length: > 0 } file && File.Exists(file) && !Commands.IsConsoleProgram(file); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    internal List<int> Programs()
    {
        const int most = 1024;
        var size = 8 + most * nint.Size;
        var place = Marshal.AllocHGlobal(size);
        try
        {
            lock (gate)
            {
                // With more than that it still says the first ones.
                if (isGone || !QueryInformationJobObject(job, 3, place, size, out _) && Marshal.GetLastPInvokeError() != 234) return [];
            }
            return [.. Enumerable.Range(0, Math.Min(most, Marshal.ReadInt32(place, 4))).Select(i => (int)Marshal.ReadIntPtr(place, 8 + i * nint.Size))];
        }
        finally { Marshal.FreeHGlobal(place); }
    }

    private static nint MakeJob()
    {
        var job = CreateJobObjectW(0, null);
        if (job == 0) throw new Win32Exception();
        // All of it ends with the last handle, which is ours. A program that asks Windows to start another one apart from it may, as in any terminal, or it would fail.
        const int killOnClose = 0x2000, breakawayOk = 0x800;
        if (Limit(job, killOnClose | breakawayOk)) return job;
        var why = new Win32Exception();
        CloseHandle(job);
        throw why;
    }

    private static bool Limit(nint job, int flags)
    {
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION of a 64-bit Windows, of which only the flags are used.
        var limits = new byte[144];
        BitConverter.TryWriteBytes(limits.AsSpan(16), flags);
        return SetInformationJobObject(job, 9, limits, limits.Length);
    }

    private (SafeProcessHandle, int) StartIn(ProcessStartInfo plan)
    {
        nint size = 0;
        InitializeProcThreadAttributeList(0, 2, 0, ref size);
        var (attributes, jobs, variables) = (Marshal.AllocHGlobal(size), Marshal.AllocHGlobal(nint.Size), Marshal.StringToHGlobalUni(Block(plan)));
        var isMade = false;
        try
        {
            Marshal.WriteIntPtr(jobs, job);
            isMade = InitializeProcThreadAttributeList(attributes, 2, 0, ref size);
            const nint itsConsole = 0x20016, itsJobs = 0x2000D;
            if (!isMade || !UpdateProcThreadAttribute(attributes, 0, itsConsole, console, nint.Size, 0, 0) || !UpdateProcThreadAttribute(attributes, 0, itsJobs, jobs, nint.Size, 0, 0)) throw new Win32Exception();
            // Without the flag and with no handles it would get ours, which aren't a console.
            var start = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), Flags = 0x100, Attributes = attributes };
            const int withAttributes = 0x80000, unicode = 0x400;
            if (!CreateProcessW(plan.FileName, new StringBuilder(Line(plan)), 0, 0, false, withAttributes | unicode, variables, plan.WorkingDirectory is { Length: > 0 } folder ? folder : null, ref start, out var its)) throw new Win32Exception();
            CloseHandle(its.Thread);
            return (new(its.Process, true), its.ProcessId);
        }
        finally
        {
            if (isMade) DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(attributes);
            Marshal.FreeHGlobal(jobs);
            Marshal.FreeHGlobal(variables);
        }
    }

    private static string Block(ProcessStartInfo plan) =>
        string.Concat(plan.Environment.Where(v => v.Value is not null).OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).Select(v => $"{v.Key}={v.Value}\0")) + "\0";

    internal static string Line(ProcessStartInfo plan) =>
        plan.ArgumentList.Count > 0 ? string.Join(' ', plan.ArgumentList.Prepend(plan.FileName).Select(Quoted)) : $"\"{plan.FileName}\"{(plan.Arguments.Length > 0 ? " " + plan.Arguments : "")}";

    /// As programs take a line apart (https://learn.microsoft.com/cpp/c-language/parsing-c-command-line-arguments).
    private static string Quoted(string word)
    {
        if (word.Length > 0 && !word.AsSpan().ContainsAny(" \t\n\v\"")) return word;
        var (line, slashes) = (new StringBuilder("\""), 0);
        foreach (var sign in word)
        {
            if (sign == '\\') { slashes++; continue; }
            line.Append('\\', sign == '"' ? slashes * 2 + 1 : slashes).Append(sign);
            slashes = 0;
        }
        return line.Append('\\', slashes * 2).Append('"').ToString();
    }

    private sealed class ProcessEnd : WaitHandle
    {
        /// The process keeps its handle.
        public ProcessEnd(SafeProcessHandle its) => SafeWaitHandle = new(its.DangerousGetHandle(), false);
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
    [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessW(string? program, StringBuilder command, nint process, nint thread, bool inherit, int flags, nint environment, string? folder, ref StartupInfoEx start, out ProcessInformation made);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(nint job, int what, byte[] limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool QueryInformationJobObject(nint job, int what, nint place, int size, out int used);
    [DllImport("kernel32.dll")] private static extern bool IsProcessInJob(nint process, nint job, out bool isIn);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(int rights, bool inherit, int process);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, int code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(SafeProcessHandle process, out int code);
}
