using System.Diagnostics;

namespace OmniGraft.App;

/// <summary>A demo that runs as a program of its own, and the way to end it.</summary>
internal sealed class DemoProcess : IDisposable
{
    private const string Variable = "OMNIGRAFT_DEMO_END";
    /// Set to ask it to end. Made before the demo starts, so that it can't be asked too soon.
    private readonly EventWaitHandle ends;
    public Process Process { get; }

    private DemoProcess(Process process, EventWaitHandle ends) => (Process, this.ends) = (process, ends);

    public static DemoProcess? Start(ProcessStartInfo start)
    {
        var name = $@"Local\OmniGraft.Demo.{Guid.NewGuid():N}";
        var ends = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        try
        {
            start.Environment[Variable] = name;
            if (Process.Start(start) is { } its) return new(its, ends);
        }
        catch { ends.Dispose(); throw; }
        ends.Dispose();
        return null;
    }

    /// In the demo: calls this once it is asked to end. A window can't be asked in its place, as it answers nothing while a dialog is open.
    public static void WhenAsked(Action end)
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 } name) return;
        try
        {
            if (EventWaitHandle.TryOpenExisting(name, out var ends)) ThreadPool.RegisterWaitForSingleObject(ends, (_, _) => end(), null, Timeout.Infinite, executeOnlyOnce: true);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.IO.IOException or ArgumentException) { }
    }

    /// Nothing in it is worth keeping, and an update can't replace a program that runs. True when it ended by itself.
    /// One that is killed leaves its icon by the clock, so that comes last.
    public bool End(TimeSpan longest)
    {
        try
        {
            ends.Set();
            if (Process.WaitForExit(longest)) return true;
            Process.Kill();
            Process.WaitForExit(longest);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return false;
    }

    public void Dispose() { Process.Dispose(); ends.Dispose(); }
}
