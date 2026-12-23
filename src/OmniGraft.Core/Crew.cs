using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Works through a list on as many processor cores as other programs leave free, and lets go of them when those need more.</summary>
internal static class Crew
{
    private static readonly TimeSpan LooksEvery = TimeSpan.FromMilliseconds(200);

    /// The same for files. Those inside Linux on Windows come last and few at a time, because all go through one slow connection.
    public static void ForEachFile<T>(IEnumerable<T> items, Func<T, string> pathOf, Action<T> work, CancellationToken cancel)
    {
        foreach (var group in items.GroupBy(i => Wsl.IsPath(pathOf(i))).OrderBy(g => g.Key))
        {
            var cores = new FreeCores();
            ForEach(group.ToList(), work, cancel, group.Key ? () => Math.Min(MostInLinux, cores.Count()) : cores.Count);
        }
        cancel.ThrowIfCancellationRequested();
    }

    internal const int MostInLinux = 4;

    /// Blocks until all is done. What an item throws stops the rest and is thrown here. Tests say how many may work at once.
    public static void ForEach<T>(IReadOnlyList<T> items, Action<T> work, CancellationToken cancel, Func<int>? allowed = null)
    {
        allowed ??= new FreeCores().Count;
        var gate = new object();
        var (next, running, most) = (0, 0, 0);
        ExceptionDispatchInfo? failed = null;
        lock (gate)
        {
            while (true)
            {
                var left = failed is null && !cancel.IsCancellationRequested ? items.Count - next : 0;
                if (left == 0 && running == 0) break;
                if (left > 0)
                {
                    most = Math.Max(1, allowed());
                    for (var more = Math.Min(most - running, left); more > 0; more--)
                    {
                        // Of the usual priority: with less, a busy PC would hardly let it run, and it holds locks that others wait for.
                        new Thread(Work) { IsBackground = true, Name = "Counting" }.Start();
                        running++;
                    }
                }
                Monitor.Wait(gate, LooksEvery);
            }
        }
        failed?.Throw();
        cancel.ThrowIfCancellationRequested();

        void Work()
        {
            while (true)
            {
                T item;
                lock (gate)
                {
                    if (failed is not null || cancel.IsCancellationRequested || next == items.Count || running > most)
                    {
                        running--;
                        Monitor.Pulse(gate);
                        return;
                    }
                    item = items[next++];
                }
                try { work(item); }
                catch (Exception e) { lock (gate) failed ??= ExceptionDispatchInfo.Capture(e); }
            }
        }
    }
}

/// <summary>How many cores other programs have left free since the last look.</summary>
internal sealed class FreeCores
{
    private (long Idle, long Total, long Own) before = Now();
    // More than this take memory, and wait for the disk without being faster.
    private const int Most = 12;
    private int last = Math.Clamp(Environment.ProcessorCount / 2, 1, Most);

    public int Count()
    {
        var now = Now();
        var (idle, total, own) = (now.Idle - before.Idle, now.Total - before.Total, now.Own - before.Own);
        // Windows counts in steps of about 16 ms, so a shorter time says little.
        if (total < TimeSpan.TicksPerMillisecond * 50 * Environment.ProcessorCount) return last;
        before = now;
        return last = Of(Environment.ProcessorCount, (double)(total - idle - own) / total);
    }

    /// One is left for what comes next, but on a busy PC a few still work, or a count would never end.
    internal static int Of(int cores, double usedByOthers) =>
        Math.Clamp((int)Math.Floor(cores * (1 - Math.Clamp(usedByOthers, 0, 1))) - 1, Math.Clamp(cores / 4, 1, 4), Math.Clamp(cores, 1, Most));

    private static (long Idle, long Total, long Own) Now() =>
        // Kernel time includes the idle time.
        GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user, Environment.CpuUsage.TotalTime.Ticks) : default;

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
