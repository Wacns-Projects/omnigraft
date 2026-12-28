using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>What was left of one limit at one time. Source and Who are as in UsageReport: they tell sign-ins, people and
/// organisations apart without naming them. Person is a mark of the Claude account together with its organisation, as Who is only the
/// organisation there. Plan is the one the service named, Extra is as in Limit, and Saved is how many saved resets the account had. Null when the sign-in didn't say, and in readings from before 0.7.0.</summary>
public sealed record LimitReading(DateTimeOffset At, string Name, double Left, DateTimeOffset? Resets,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Source = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Who = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Person = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Plan = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Extra = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Saved = null)
{
    /// Whether the limit covers only one kind of work. Lines from before that was kept don't say, but the general limits of Claude have only these names.
    public bool IsExtra(Provider app) => Extra || app == Provider.Claude && Name is not ("5-hour" or "Weekly");
}

/// <summary>The readings between two resets. Reset is when the limit reset after them, or null when it hasn't yet.</summary>
public sealed record LimitSpan(DateTimeOffset From, DateTimeOffset To, double Least, DateTimeOffset LeastAt, DateTimeOffset? Reset);

/// <summary>Past readings of each account's limits, in the history folder: a file for each account with a line for each limit.
/// It never asks a service for one.</summary>
public sealed class LimitHistory(string root)
{
    public const int KeptDays = 90;
    /// Services report the same reset a few seconds apart on each read.
    private static readonly TimeSpan SameReset = TimeSpan.FromHours(1);
    /// Often enough to tell a limit that didn't change from a PC that was off.
    private static readonly TimeSpan AtLeastEvery = TimeSpan.FromHours(1);
    /// Less than this could be a rounding difference between two readings.
    private const double TrulyBack = 5;

    private sealed record Known(long Length, DateTimeOffset Trimmed, Dictionary<(string, string?, string?, string?), LimitReading> Last);

    private readonly Lock gate = new();
    private readonly Dictionary<string, Known> files = [];

    internal string PathOf(Account account) => Path.Combine(root, "history",
        $"{Providers.Key(account.Provider)}-{TokenRecords.Hash(account.DataDir is { } folder ? Files.Full(folder).ToLowerInvariant() : Account.DefaultName):x16}.jsonl");

    /// Adds what is new. A limit that didn't change gets a line once an hour, and with the first reading of each day here, which shows what the day began with (DailyShare).
    public void Add(Account account, IReadOnlyList<LimitReading> readings)
    {
        if (readings.Count == 0) return;
        lock (gate)
        {
            var path = PathOf(account);
            var known = Current(path, readings.Max(r => r.At));
            var text = new StringBuilder();
            foreach (var reading in readings.Select(Tidy))
            {
                var key = (reading.Name, reading.Source, reading.Who, reading.Person);
                if (known.Last.TryGetValue(key, out var last) && Same(last, reading) && (reading.Plan is null || last.Plan == reading.Plan) && last.Saved == reading.Saved && (reading.At - last.At).Duration() < AtLeastEvery
                    && reading.At.ToLocalTime().Date == last.At.ToLocalTime().Date) continue;
                known.Last[key] = reading;
                text.Append(JsonSerializer.Serialize(reading)).Append('\n');
            }
            // Known again only once it is on the disk, or a write that failed would count as saved.
            files.Remove(path);
            if (text.Length > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                Files.Retry(() => { File.AppendAllText(path, text.ToString()); return true; });
            }
            files[path] = known with { Length = Length(path) };
        }
    }

    /// Drops the lines that are too old, as Add does.
    public void Trim(Account account, DateTimeOffset now)
    {
        lock (gate) Current(PathOf(account), now);
    }

    /// Every reading that is still there, whoever was signed in, the oldest first.
    public IReadOnlyList<LimitReading> Load(Account account) => Read(PathOf(account)).Readings;

    /// Erases the readings of everybody who used the account.
    public void Forget(Account account)
    {
        var path = PathOf(account);
        lock (gate)
        {
            files.Remove(path);
            try { Files.Retry(() => { File.Delete(path); return true; }); }
            catch (DirectoryNotFoundException) { }
        }
    }

    /// Erases the readings that don't say whose they are, because the next ones could be somebody else's.
    /// Only those of one sign-in, unless source is null.
    public void ForgetUnknown(Account account, DateTimeOffset now, string? source = null)
    {
        var path = PathOf(account);
        bool Goes(string? from, string? who) => who is null && (source is null || from == source);
        lock (gate)
        {
            if (!Current(path, now).Last.Keys.Any(k => Goes(k.Item2, k.Item3))) return;
            files.Remove(path);
            Write(path, Read(path).Readings.Where(r => !Goes(r.Source, r.Who)));
        }
    }

    /// Splits the readings of one limit, in order, where it reset.
    public static IReadOnlyList<LimitSpan> Spans(IReadOnlyList<LimitReading> readings)
    {
        var spans = new List<LimitSpan>();
        LimitReading? before = null;
        foreach (var reading in readings)
        {
            if (before is not null && ResetBetween(before, reading) is { } reset)
            {
                // The service can still send the old figures just after a reset. They say nothing about the time since.
                if (spans.Count > 1 && (spans[^2].Reset - before.Resets)?.Duration() < TimeSpan.FromMinutes(1)) spans.RemoveAt(spans.Count - 1);
                else spans[^1] = spans[^1] with { Reset = reset };
                before = null;
            }
            if (before is null) spans.Add(new(reading.At, reading.At, reading.Left, reading.At, null));
            else spans[^1] = reading.Left < spans[^1].Least ? spans[^1] with { To = reading.At, Least = reading.Left, LeastAt = reading.At } : spans[^1] with { To = reading.At };
            before = reading;
        }
        return spans;
    }

    private static DateTimeOffset? ResetBetween(LimitReading before, LimitReading after)
    {
        // A limit that nobody used has nothing to give back.
        if (before.Left < 100 && before.Resets > before.At && before.Resets <= after.At) return before.Resets;
        // Earlier than it was due, or the service never said when.
        return after.Left - before.Left >= TrulyBack ? after.At : null;
    }

    /// One line for each reading, for a spreadsheet. The times are the PC's own.
    public static string Csv(Account account, IEnumerable<LimitReading> readings)
    {
        var text = new StringBuilder("time,app,limit,percent_left,resets\r\n");
        static string? Time(DateTimeOffset? at) => at?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        foreach (var r in readings)
            text.AppendJoin(',', Time(r.At), Providers.Label(account.Provider), TokenExport.Cell(r.Name), r.Left.ToString("0.#", CultureInfo.InvariantCulture), Time(r.Resets)).Append("\r\n");
        return text.ToString();
    }

    /// Never rounded up to a whole percent it hasn't, and next to nothing must not become nothing.
    private static LimitReading Tidy(LimitReading r) => r with
    {
        At = r.At.ToUniversalTime(), Resets = r.Resets?.ToUniversalTime(), Left = r.Left <= 0 ? 0 : Math.Clamp(Math.Floor(r.Left * 10) / 10, 0.1, 100),
    };

    /// To the whole percent, as it is shown: rounded down, and less than one isn't none.
    private static bool Same(LimitReading a, LimitReading b) => Math.Floor(a.Left) == Math.Floor(b.Left) && a.Left > 0 == b.Left > 0
        && (a.Resets, b.Resets) switch { ({ } one, { } other) => (one - other).Duration() < SameReset, (null, null) => true, _ => false };

    private static long Length(string path) => new FileInfo(path) is { Exists: true } file ? file.Length : 0;

    private Known Current(string path, DateTimeOffset now) =>
        // Another length means that somebody else changed or removed the file.
        files.GetValueOrDefault(path) is { } known && known.Length == Length(path) && (now - known.Trimmed).Duration() <= TimeSpan.FromDays(1)
            ? known : files[path] = Trim(path, now);

    private static Known Trim(string path, DateTimeOffset now)
    {
        var (all, whole) = Read(path);
        var kept = all.Where(r => r.At > now.AddDays(-KeptDays)).ToList();
        if (kept.Count < all.Count || !whole) Write(path, kept);
        return new(Length(path), now, kept.GroupBy(r => (r.Name, r.Source, r.Who, r.Person)).ToDictionary(g => g.Key, g => g.Last()));
    }

    private static void Write(string path, IEnumerable<LimitReading> readings) => Files.WriteAtomic(path, string.Concat(readings.Select(r => JsonSerializer.Serialize(r) + "\n")));

    /// Whole is false when a line can't be read, as after a power cut. It costs only itself.
    private static (IReadOnlyList<LimitReading> Readings, bool Whole) Read(string path)
    {
        string text;
        try { text = Files.Retry(() => File.ReadAllText(path)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return ([], true); }
        var (readings, whole) = (new List<LimitReading>(), text.Length == 0 || text[^1] == '\n');
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            LimitReading? reading = null;
            try { reading = JsonSerializer.Deserialize<LimitReading>(line); }
            catch (JsonException) { }
            if (reading is { Name.Length: > 0, Left: >= 0 and <= 100 }) readings.Add(reading);
            else whole = false;
        }
        // The clock may have been set back in between.
        return (readings.OrderBy(r => r.At).ToList(), whole);
    }
}
