using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace OmniGraft.Core;

/// <summary>A command without a window, which ends with OmniGraft and takes all it started along.</summary>
internal sealed class LiveWire : ILiveWire
{
    /// A picture in an answer can be large. What is longer is nothing that is said here.
    internal const int LongestLine = 64 << 20;
    private readonly Process process;
    private readonly IDisposable tree;
    private readonly SemaphoreSlim writing = new(1);
    private readonly char[] part = new char[16_384];
    private int at, count, isOver;
    private string last = "";

    public LiveWire(ProcessStartInfo start)
    {
        (start.CreateNoWindow, start.UseShellExecute) = (true, false);
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.StandardInputEncoding = start.StandardOutputEncoding = start.StandardErrorEncoding = new UTF8Encoding(false);
        process = Launcher.Start(start);
        tree = OneProgram.EndsWithUs(process);
        process.ErrorDataReceived += (_, e) => { if (AgentRun.LastLine(Plain(e.Data ?? "")) is { Length: > 0 } line) last = line; };
        process.BeginErrorReadLine();
    }

    public string LastWords => last;

    /// Colours for a terminal.
    private static string Plain(string text) => text.Contains('\x1b') ? System.Text.RegularExpressions.Regex.Replace(text, @"\x1b\[[0-9;]*[A-Za-z]", "") : text;

    public async Task<string?> ReadAsync(CancellationToken cancel)
    {
        var line = new StringBuilder();
        while (true)
        {
            if (at == count)
            {
                (at, count) = (0, await process.StandardOutput.ReadAsync(part, cancel));
                if (count == 0) return line.Length > 0 ? line.ToString() : null;
            }
            var end = Array.IndexOf(part, '\n', at, count - at);
            line.Append(part, at, (end < 0 ? count : end) - at);
            if (line.Length > LongestLine) throw new IOException(Phrase.Of("The command sent more at once than can be read."));
            at = end < 0 ? count : end + 1;
            if (end >= 0) return line.ToString().TrimEnd('\r');
        }
    }

    public async Task WriteAsync(string line, CancellationToken cancel)
    {
        await writing.WaitAsync(cancel);
        try
        {
            await process.StandardInput.WriteAsync((line + "\n").AsMemory(), cancel);
            await process.StandardInput.FlushAsync(cancel);
        }
        finally { writing.Release(); }
    }

    public void End()
    {
        // A line that is being written goes first, but one that can't be written mustn't hold this up.
        var mine = writing.Wait(TimeSpan.FromSeconds(1));
        try { process.StandardInput.Close(); }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException) { }
        finally { if (mine) writing.Release(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isOver, 1) != 0) return;
        try { process.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException) { }
        tree.Dispose();
        process.Dispose();
    }
}
