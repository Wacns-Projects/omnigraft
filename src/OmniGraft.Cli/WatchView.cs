using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using OmniGraft.Core;

/// <summary>The limits, kept open in a terminal. In a file or for another program it writes a new table below the last one whenever something was read.</summary>
internal static partial class WatchView
{
    private const string Clear = "\e[K";

    /// A row of the table is cut where the window ends, and a message goes on in the next line.
    internal readonly record struct Line(string Text, bool IsRow = false);

    /// Until Ctrl+C.
    public static async Task RunAsync(Func<IReadOnlyList<Account>> accounts, int every, Func<Account, string> title, CancellationTokenSource stop)
    {
        // Once more ends it at once, whatever it is waiting for.
        Console.CancelKeyPress += (_, e) => { if (!stop.IsCancellationRequested) { e.Cancel = true; stop.Cancel(); } };
        var store = new AccountStore(AccountStore.DefaultRoot);
        var gate = new ReadGate(store.Root);
        var watch = new LimitWatch(TimeSpan.FromMinutes(every), async a =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(60));
            return await Usage.ReadAsync(a, gate, store.All(), limit.Token);
        }, a => LastReading.Of(a, gate), () => DateTimeOffset.UtcNow, a => AccountNetwork.Allows(a, store.Root));

        var isScreen = !Console.IsOutputRedirected && OpenScreen();
        using var plain = isScreen ? null : Plain();
        List<Line> shown = [new("Reading the limits...")];
        var footer = $"An account is asked again after {(every == 1 ? "a minute" : $"{every} minutes")}. Ctrl+C ends.";
        Task? reading = null;
        try
        {
            if (isScreen) Draw(shown, footer);
            for (var (next, size) = (0L, (0, 0)); ;)
            {
                var isNew = false;
                if (Environment.TickCount64 >= next)
                {
                    var look = Task.Run(async () => Lines(await LookAsync(), title));
                    reading = look;
                    var lines = await look.WaitAsync(stop.Token);
                    (isNew, shown, next) = (!lines.SequenceEqual(shown), lines, Environment.TickCount64 + 60_000);
                }
                if (isScreen && (isNew || size != (Console.WindowWidth, Console.WindowHeight))) { Draw(shown, footer); size = (Console.WindowWidth, Console.WindowHeight); }
                if (plain is not null && isNew)
                {
                    plain.WriteLine($"{DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)}");
                    foreach (var line in shown) plain.WriteLine(line.Text);
                    plain.WriteLine();
                }
                await Task.Delay(500, stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        // Nobody reads it any more.
        catch (IOException) when (plain is not null) { stop.Cancel(); }
        finally
        {
            if (isScreen)
            {
                Console.Write("\e[?25h\e[?1049l");
                foreach (var line in shown) Console.WriteLine(line.Text);
            }
            stop.Cancel();
            var ending = EndedAsync(reading, Usage.FinishAsync);
            if (await Task.WhenAny(ending, Task.Delay(1500)) != ending) Console.Error.WriteLine("Waiting up to a minute for a check to end. Ctrl+C again ends it now, which can cost a sign-in that is being renewed.");
            await ending;
        }

        async Task<IReadOnlyList<WatchedLimits>> LookAsync() => await watch.LookAsync(accounts());
    }

    /// A command that was cut short may still be saving a sign-in. Only when the reading is over is it known which ones have to finish.
    internal static async Task EndedAsync(Task? reading, Func<Task> finish)
    {
        if (reading is not null) await reading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await finish();
    }

    internal static List<Line> Lines(IReadOnlyList<WatchedLimits> all, Func<Account, string> title)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = all.Where(a => a.Reading is not null).SelectMany(a => a.Reading!.Limits.Select(l => new[]
        {
            Providers.Label(a.Account.Provider), a.Account.Name, l.Name, LimitText.Left(l), LimitText.Pace(l, a.Reading.Read, now) ?? "-",
            l.Resets is { } resets ? LimitText.When(resets, now) : "-", LimitText.When(a.Reading.Read, now),
        })).ToList();
        List<Line> lines = rows.Count == 0 ? [] : [.. Table.Lines(["APP", "NAME", "LIMIT", "LEFT", "PACE", "RESETS", "READ"], rows).Select(l => new Line(l, IsRow: true))];
        foreach (var a in all)
            if (a.Reading?.Stopped is { } stopped) lines.Add(new($"{title(a.Account)}: {stopped}"));
        foreach (var a in all)
            if (a.Problem is { } problem) lines.Add(new($"{title(a.Account)}: {AccountFile.Plain(problem)}"));
            else if (a.Reading is not { Limits.Count: > 0 }) lines.Add(new($"{title(a.Account)}: no limits are known now."));
        return all.Count == 0 ? [new("Usage checks are off for these accounts.")] : lines;
    }

    /// The last column stays empty, as some terminals go on in the next line after it.
    internal static List<string> Fit(IEnumerable<Line> lines, int width)
    {
        var most = Math.Max(width - 1, 1);
        var all = new List<string>();
        foreach (var (text, isRow) in lines)
        {
            var rest = text;
            while (!isRow && rest.Length > most)
            {
                var end = rest.LastIndexOf(' ', most);
                all.Add(rest[..(end > 0 ? end : most)]);
                rest = rest[(end > 0 ? end + 1 : most)..];
            }
            all.Add(rest.Length > most ? rest[..most] : rest);
        }
        return all;
    }

    private static void Draw(List<Line> shown, string footer)
    {
        var (width, height) = (Math.Max(Console.WindowWidth, 2), Math.Max(Console.WindowHeight, 4));
        var lines = Fit(shown, width);
        var fits = lines.Count + 2 <= height ? lines : [.. lines.Take(height - 3), $"... and {lines.Count - height + 3} more lines. Make the window higher to see them."];
        Console.Write("\e[?25l\e[H" + string.Join("\r\n", fits.Append("").Append(footer).Select(l => (l.Length < width ? l : l[..(width - 1)]) + Clear)) + "\e[J");
    }

    /// A page of its own, so that what was in the terminal is there again afterwards. False in a console that can't do it.
    private static bool OpenScreen()
    {
        var output = GetStdHandle(-11);
        if (!GetConsoleMode(output, out var mode) || !SetConsoleMode(output, mode | 4)) return false;
        Console.Write("\e[?1049h");
        return true;
    }

    /// Console.Out says nothing when the program behind a pipe has ended, and this would go on forever.
    private static StreamWriter Plain() => new(Console.IsOutputRedirected ? new FileStream(new SafeFileHandle(GetStdHandle(-11), false), FileAccess.Write, 1) : Console.OpenStandardOutput(),
        Output.IsFile ? new UTF8Encoding(false) : Console.OutputEncoding is UTF8Encoding ? new UTF8Encoding(false) : Console.OutputEncoding) { AutoFlush = true };

    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleMode(nint handle, out int mode);
    [DllImport("kernel32.dll")] private static extern bool SetConsoleMode(nint handle, int mode);
}

internal static class Table
{
    public static List<string> Lines(string[] header, IEnumerable<string[]> body)
    {
        // An email address or a note can come from a file of somebody else, and hold codes that repaint the terminal.
        var rows = body.Prepend(header).Select(r => r.Select(AccountFile.Plain).ToArray()).ToList();
        var widths = header.Select((_, column) => rows.Max(r => r[column].Length)).ToArray();
        return rows.Select(row => string.Join("  ", row.Select((cell, column) => cell.PadRight(widths[column]))).TrimEnd()).ToList();
    }
}
