using System.Globalization;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// Antigravity's command keeps a file locked for each conversation that is open in a terminal, and Windows lets go of it when that program ends.
/// Its record says what was asked and done. Only its own log says when it asks for a permission. Tried with 1.5.20 on 29 December 2026.
public sealed partial class AgentWatch
{
    private readonly Dictionary<string, (long Length, DateTime Written, AntigravityTurn? Turn)> antigravityTurns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, (DateTimeOffset Start, AntigravityLog? Log)> logs = [];
    /// Asking Windows takes a moment, and the program stays the same for as long as it runs.
    private readonly Dictionary<string, (int Process, DateTimeOffset? Start)> antigravityHolders = new(StringComparer.OrdinalIgnoreCase);

    private List<Agent> OfAntigravity(Account account, CancellationToken cancel)
    {
        var home = TokenRecords.Home(account);
        var place = Path.Combine(home, "antigravity-cli");
        var presence = Path.Combine(place, "presence");
        // Never through a link, which could lead into another account.
        if (!Directory.Exists(presence) || !account.IsDefault && new[] { Path.GetDirectoryName(home)!, home, place, presence }.Any(Files.IsLink)) return [];
        var open = new DirectoryInfo(presence).EnumerateFiles("*.lock", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(f => Guid.TryParseExact(Path.GetFileNameWithoutExtension(f.Name), "D", out _) && IsLocked(f.FullName))
            .Select(f => (Id: Path.GetFileNameWithoutExtension(f.Name), Lock: f.FullName,
                Record: new FileInfo(Path.Combine(place, "brain", Path.GetFileNameWithoutExtension(f.Name), ".system_generated", "logs", "transcript.jsonl"))))
            // One without a record was asked nothing.
            .Where(s => s.Record.Exists && (account.IsDefault || !Files.IsLink(s.Record.FullName))).ToList();
        foreach (var gone in antigravityHolders.Keys.Where(k => k.StartsWith(presence + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && open.All(o => !o.Lock.Equals(k, StringComparison.OrdinalIgnoreCase))).ToList()) antigravityHolders.Remove(gone);
        if (open.Count == 0) return [];
        var chats = ChatsOf(account, open.Select(s => (s.Id, $"{System.Numerics.BitOperations.Log2((ulong)s.Record.Length)}")), cancel);
        var found = new List<(Agent Agent, AntigravityTurn? Turn, AntigravityLog? Log)>();
        foreach (var (id, file, record) in open)
        {
            cancel.ThrowIfCancellationRequested();
            var (chat, turn, (process, start)) = (chats.GetValueOrDefault(id), TurnOf(record), HolderOfAntigravity(file));
            var log = process > 0 && start is { } began ? LogOf(Path.Combine(place, "log"), process, began) : null;
            DateTimeOffset written = record.LastWriteTimeUtc;
            // Given up before it answered, which the record doesn't say.
            var isStopped = log?.Stopped.TryGetValue(id, out var stop) == true && stop >= turn?.At;
            // What an earlier program was at when it ended doesn't go on.
            var works = turn is { Works: true } && !isStopped && !(start - TimeSpan.FromSeconds(5) > turn.At);
            var state = !works ? turn is null && record.Length > 0 ? AgentState.Unknown : AgentState.Idle : now() - written > Doubtful ? AgentState.Unknown : AgentState.Working;
            found.Add((new(account, id, state, works ? turn!.Began ?? turn.At : turn?.At)
            {
                Folder = chat?.Folder ?? "", Chat = chat, Steps = chat is null ? [] : EndOf(chat).Steps, Written = written, Began = turn?.Began, Terminal = process,
            }, works ? turn : null, log));
        }
        // The log doesn't say which conversation the question belongs to, so it has to be the only one at work in that program.
        foreach (var its in found.Where(f => f is { Log: not null, Turn: not null }).GroupBy(f => f.Agent.Terminal).ToList())
            if (its.ToList() is [var (agent, turn, log)] && log!.Asks.Where(a => a.Key > turn!.Step).Select(a => (DateTimeOffset?)a.Value).Min() is { } since)
                found[found.FindIndex(f => f.Agent.Key == agent.Key)] = (agent with { State = AgentState.Waiting, Since = since, WaitingFor = Phrase.Of("a permission") }, turn, log);
        return [.. found.Select(f => f.Agent)];
    }

    /// Reading the first byte fails while another program has it locked. Nothing is locked or changed by that.
    internal static bool IsLocked(string file)
    {
        try
        {
            using var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            RandomAccess.Read(handle, new byte[1].AsSpan(), 0);
            return false;
        }
        catch (IOException e) { return e.HResult == unchecked((int)0x80070021); } // ERROR_LOCK_VIOLATION
        catch (UnauthorizedAccessException) { return false; }
    }

    private (int Process, DateTimeOffset? Start) HolderOfAntigravity(string file)
    {
        if (antigravityHolders.TryGetValue(file, out var known) && known.Start is not null && startOf(known.Process) == known.Start) return known;
        if (holderOf(file) is not (> 0 and var holder) || startOf(holder) is not { } start) return (0, null);
        return antigravityHolders[file] = (holder, start);
    }

    /// Null when no line of it could be read.
    private AntigravityTurn? TurnOf(FileInfo record)
    {
        looked.Add(record.FullName);
        if (antigravityTurns.TryGetValue(record.FullName, out var known) && (known.Length, known.Written) == (record.Length, record.LastWriteTimeUtc)) return known.Turn;
        foreach (var old in antigravityTurns.Keys.Where(f => !looked.Contains(f) && !File.Exists(f)).ToList()) antigravityTurns.Remove(old);
        try
        {
            AntigravityTurn? turn = null;
            foreach (var tail in Tails)
            {
                turn = AntigravityTurn.Read(record.FullName, tail);
                if (turn is { Began: not null } || record.Length <= tail) break;
            }
            antigravityTurns[record.FullName] = (record.Length, record.LastWriteTimeUtc, turn);
            return turn;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return known.Turn; }
    }

    private AntigravityLog? LogOf(string folder, int process, DateTimeOffset start)
    {
        if (!logs.TryGetValue(process, out var known) || known.Start != start || known.Log is null && now() - start < TimeSpan.FromMinutes(1))
        {
            foreach (var ended in logs.Where(l => startOf(l.Key) != l.Value.Start).Select(l => l.Key).ToList()) logs.Remove(ended);
            logs[process] = known = (start, AntigravityLog.Find(folder, process, start));
        }
        return known.Log is { } log && log.Update() ? log : null;
    }
}

/// <summary>Where a conversation of Antigravity stands, from the end of its record. Step is the number of its last line.</summary>
internal sealed record AntigravityTurn(bool Works, DateTimeOffset? Began, DateTimeOffset? At, long Step)
{
    public static AntigravityTurn? Read(string file, int tail)
    {
        AntigravityTurn? turn = null;
        using var stream = ChatFiles.Open(file, out _);
        var isCut = stream.Length > tail;
        if (isCut) stream.Seek(-tail, SeekOrigin.End);
        TokenRecords.EachLine(stream, line =>
        {
            // The first one begins somewhere in its middle.
            if (isCut) { isCut = false; return; }
            if (line.IsEmpty || TokenRecords.Parse(line) is not { } parsed) return;
            using (parsed)
            {
                var entry = parsed.RootElement;
                var (at, step) = (entry.Field("created_at").Date() ?? turn?.At, (long)(entry.Field("step_index").Number() ?? turn?.Step ?? 0));
                turn = entry.Field("type").Text() switch
                {
                    "USER_INPUT" => new(true, at, at, step),
                    // Stopped by the person, or a permission was refused.
                    _ when entry.Field("status").Text() == "CANCELED" => new(false, turn?.Began, at, step),
                    // An answer that asks for no tool is the last of its turn.
                    "PLANNER_RESPONSE" => new(entry.Field("tool_calls") is { ValueKind: System.Text.Json.JsonValueKind.Array } calls && calls.GetArrayLength() > 0, turn?.Began, at, step),
                    _ => turn is null ? null : turn with { Step = step },
                };
            }
        }, default);
        return turn;
    }
}

/// <summary>The log that Antigravity's command writes for each time it is started. Only when it asks for a permission, was answered or stopped is taken from it.</summary>
internal sealed partial class AntigravityLog(string file, int process, DateTime began)
{
    private const int Most = 64 << 20;
    private long read;
    private bool isShared, isIts;

    /// When it began to ask, by the number of the step it asks for.
    public Dictionary<long, DateTimeOffset> Asks { get; } = [];
    /// When a conversation was last stopped by the person.
    public Dictionary<string, DateTimeOffset> Stopped { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// Its name has the second in which the program began.
    public static AntigravityLog? Find(string folder, int process, DateTimeOffset start)
    {
        if (!Directory.Exists(folder) || Files.IsLink(folder)) return null;
        var from = start.LocalDateTime;
        foreach (var second in Enumerable.Range(-1, 12).Select(s => from.AddSeconds(s)))
        {
            var log = new AntigravityLog(Path.Combine(folder, $"cli-{second.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.log"), process, second);
            if (log.Update()) return log;
        }
        return null;
    }

    /// Reads what was added. False when it isn't the log of this program alone: two that begin in the same second write into one, and then nobody can tell whose question it is.
    public bool Update()
    {
        try
        {
            if (!File.Exists(file) || Files.IsLink(file)) return false;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < read || stream.Length - read > Most) return false;
            stream.Seek(read, SeekOrigin.Begin);
            var bytes = new byte[stream.Length - read];
            var end = bytes.AsSpan(0, stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)).LastIndexOf((byte)'\n') + 1;
            // The last line may not be whole yet.
            foreach (var line in System.Text.Encoding.UTF8.GetString(bytes, 0, end).Split('\n')) Add(line);
            read += end;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return isIts && !isShared;
    }

    private void Add(string line)
    {
        if (Began().Match(line) is { Success: true } began) { if (began.Groups[1].Value == $"{process}") isIts = true; else isShared = true; }
        else if (Asked().Match(line) is { Success: true } asked && At(line) is { } since) Asks[long.Parse(asked.Groups[1].Value, CultureInfo.InvariantCulture)] = since;
        else if (Answered().Match(line) is { Success: true } answered) Asks.Remove(long.Parse(answered.Groups[1].Value, CultureInfo.InvariantCulture));
        else if (GivenUp().Match(line) is { Success: true } stopped && At(line) is { } at) { Stopped[stopped.Groups[1].Value] = at; Asks.Clear(); }
    }

    /// Such as I1229 18:57:36.775161, in the time of this PC and without the year.
    /// One that seems to be from before the program began is of the year after. An hour is left for a clock that was put back.
    private DateTimeOffset? At(string line) => InYear(line, began.Year) is { } at ? at < began.AddHours(-1) ? InYear(line, began.Year + 1) : at : null;
    private static DateTime? InYear(string line, int year) =>
        line.Length > 21 && DateTime.TryParseExact($"{year}{line[1..21]}", "yyyyMMdd HH:mm:ss.ffffff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? DateTime.SpecifyKind(at, DateTimeKind.Local) : null;

    [GeneratedRegex(@"\] Starting language server process with pid (\d{1,9})\b")] private static partial Regex Began();
    [GeneratedRegex(@"\] Surfacing tool confirmation: .* at step (\d{1,9})\s*$")] private static partial Regex Asked();
    [GeneratedRegex(@"\] Responding to tool confirmation: .*\bstepIdx=(\d{1,9})\b")] private static partial Regex Answered();
    [GeneratedRegex(@"\] Cancel requested for cascade ([0-9a-f-]{36})\b")] private static partial Regex GivenUp();
}
