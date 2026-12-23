using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Unknown: the tool doesn't record it, or in words this version doesn't know.</summary>
public enum AgentState { Waiting, Working, Idle, Unknown }

/// <summary>A session that is open now. Since is when it began to wait or stopped, and while it works, when it was last asked something.
/// WaitingFor is in the tool's own words. Steps are the last ones, each on one line. Chat is null until its record is found.</summary>
public sealed record Agent(Account Home, string Id, AgentState State, DateTimeOffset? Since)
{
    public string WaitingFor { get; init; } = "";
    public string Folder { get; init; } = "";
    public IReadOnlyList<string> Steps { get; init; } = [];
    public Chat? Chat { get; init; }
    /// 0 when the records don't name it.
    public int Process { get; init; }
    /// With the folder, because a copy of the conversation can be open as another account.
    public string Key => $"{Home.Provider}/{Files.Full(TokenRecords.Home(Home)).ToUpperInvariant()}/{Id}";
}

/// <summary>Looks at which sessions of Claude Code and Codex are open. It only reads what the tools write by themselves, and asks nothing of them.
/// Claude Code has a small file for each. Codex has none, so its sessions are told from the ends of its records, which don't say when one waits
/// for a permission. Used by one thread at a time.</summary>
public sealed class AgentWatch
{
    /// One of Codex that has finished stays this long, because nothing tells whether it is still open.
    internal static readonly TimeSpan Finished = TimeSpan.FromHours(1);
    private const int MostSteps = 5;
    private static readonly TimeSpan ListsAgain = TimeSpan.FromMinutes(5), ListsNew = TimeSpan.FromSeconds(30);
    /// Most turns begin within the first of these. A longer look is only taken when it has to be.
    private static readonly int[] Tails = [256 << 10, 4 << 20, 64 << 20];

    private readonly Func<int, DateTimeOffset?> startOf;
    private readonly Func<IReadOnlyList<DateTimeOffset>> codexStarts;
    private readonly Func<DateTimeOffset> now;
    private readonly Dictionary<string, (DateTimeOffset At, Dictionary<string, Chat> Chats)> lists = [];
    private readonly Dictionary<string, (long Length, DateTime Written, End End)> ends = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> looked = new(StringComparer.OrdinalIgnoreCase);

    public AgentWatch() : this(StartOf, CodexStarts, () => DateTimeOffset.Now) { }

    /// Tests say which processes there are.
    internal AgentWatch(Func<int, DateTimeOffset?> startOf, Func<IReadOnlyList<DateTimeOffset>> codexStarts, Func<DateTimeOffset> now) =>
        (this.startOf, this.codexStarts, this.now) = (startOf, codexStarts, now);

    /// Those that wait first, then those at work, each with the latest first.
    public IReadOnlyList<Agent> Look(IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        var (found, seen) = (new List<Agent>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var starts = codexStarts();
        looked.Clear();
        foreach (var account in accounts)
        {
            cancel.ThrowIfCancellationRequested();
            // Two entries can use one folder.
            if (account.Provider == Provider.Antigravity || !seen.Add($"{account.Provider}/{Files.Full(TokenRecords.Home(account))}")) continue;
            try { found.AddRange(account.Provider == Provider.Claude ? OfClaude(account, cancel) : OfCodex(account, starts, cancel)); }
            // The other accounts are still good.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        foreach (var gone in ends.Keys.Where(f => !looked.Contains(f)).ToList()) ends.Remove(gone);
        return found.DistinctBy(a => a.Key).OrderBy(a => a.State).ThenByDescending(a => a.Since ?? DateTimeOffset.MinValue).ToList();
    }

    private IEnumerable<Agent> OfClaude(Account account, CancellationToken cancel)
    {
        var folder = Path.Combine(TokenRecords.Home(account), "sessions");
        if (!Directory.Exists(folder) || Files.IsLink(folder)) yield break;
        var open = new List<(JsonElement About, string Id, int Process)>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.json", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            // Between two looks it is written anew, and then the next look has it.
            if (JsonFields.ReadFile(file.FullName) is { } about && about.Field("sessionId").Text() is { } id && about.Field("pid").Number() is > 0 and < int.MaxValue and var pid
                // A file can outlive its process, whose number another one may have by now.
                && startOf((int)pid) is { } started && started <= At(about, "updatedAt", "startedAt") + TimeSpan.FromSeconds(5)) open.Add((about, id, (int)pid));
        var chats = ChatsOf(account, open.Select(o => o.Id), cancel);
        foreach (var (about, id, process) in open)
        {
            var state = about.Field("status").Text() switch { "busy" => AgentState.Working, "waiting" => AgentState.Waiting, "idle" => AgentState.Idle, _ => AgentState.Unknown };
            var chat = chats.GetValueOrDefault(id);
            yield return new(account, id, state, state == AgentState.Working ? At(about, "promptedAt", "statusUpdatedAt") : At(about, "statusUpdatedAt"))
            {
                WaitingFor = state == AgentState.Waiting ? ClaudeChats.OneLine(about.Field("waitingFor").Text() ?? "") : "", Folder = about.Field("cwd").Text() ?? "",
                Process = process, Chat = chat, Steps = chat is null ? [] : EndOf(chat).Steps,
            };
        }

        static DateTimeOffset? At(JsonElement about, params string[] names) =>
            names.Select(n => about.Field(n).Number()).FirstOrDefault(n => n is > 0 and < 1e14) is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;
    }

    private List<Agent> OfCodex(Account account, IReadOnlyList<DateTimeOffset> starts, CancellationToken cancel)
    {
        // No Codex runs, so nothing of it does.
        if (starts.Count == 0) return [];
        var recent = TokenRecords.Files(account).Where(f => f.File.Name.EndsWith(".jsonl") && f.File.LastWriteTimeUtc > now().UtcDateTime - TimeSpan.FromDays(1)
            // What was cut off when Codex ended is still open in its record.
            && starts.Any(s => s.UtcDateTime <= f.File.LastWriteTimeUtc)).Select(f => f.File).ToList();
        if (recent.Count == 0) return [];
        var chats = ChatsOf(account, recent.Select(f => f.FullName), cancel);
        var found = new List<Agent>();
        foreach (var file in recent)
        {
            // Helpers aren't among the chats.
            if (!chats.TryGetValue(file.FullName, out var chat)) continue;
            var end = EndOf(chat);
            if (end.Works is not { } works || !works && now() - end.At > Finished) continue;
            found.Add(new(account, chat.Id, works ? AgentState.Working : AgentState.Idle, end.At) { Folder = chat.Folder, Chat = chat, Steps = end.Steps });
        }
        return found;
    }

    /// The chats of an account by their id and file. Listing them takes a moment, so it is only done again for a new one or after a while.
    private Dictionary<string, Chat> ChatsOf(Account account, IEnumerable<string> wanted, CancellationToken cancel)
    {
        var (key, time) = ($"{account.Provider}/{TokenRecords.Home(account)}", now());
        if (lists.TryGetValue(key, out var known) && time - known.At < (wanted.All(known.Chats.ContainsKey) ? ListsAgain : ListsNew)) return known.Chats;
        var chats = new Dictionary<string, Chat>(StringComparer.OrdinalIgnoreCase);
        foreach (var chat in ChatFiles.List(account, cancel).Chats) (chats[chat.Id], chats[chat.File]) = (chat, chat);
        lists[key] = (time, chats);
        return chats;
    }

    /// <summary>What the last lines of a record say. Works is null when no turn begins or ends in them.</summary>
    private sealed record End(IReadOnlyList<string> Steps, bool? Works, DateTimeOffset? At);

    private End EndOf(Chat chat)
    {
        try
        {
            looked.Add(chat.File);
            var file = new FileInfo(chat.File);
            var before = ends.TryGetValue(chat.File, out var known) ? known : default;
            if (before.End is { } same && before.Length == file.Length && before.Written == file.LastWriteTimeUtc) return same;
            var end = Read(chat, Tails[0]);
            // Only Codex records say when a turn begins and ends. When none did in what was added since, it is as it was.
            if (chat.Home.Provider == Provider.ChatGpt && end.Works is null)
                if (before.End is { } was && file.Length >= before.Length && file.Length - before.Length < Tails[0] / 2) end = end with { Works = was.Works, At = was.At };
                else foreach (var more in Tails.Skip(1).TakeWhile(_ => end.Works is null)) if (file.Length > Tails[0]) end = Read(chat, more);
            ends[chat.File] = (file.Length, file.LastWriteTimeUtc, end);
            return end;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return new([], null, null); }
    }

    private static End Read(Chat chat, int tail)
    {
        var (last, works, at) = (new Queue<string>(), (bool?)null, (DateTimeOffset?)null);
        var steps = ChatReader.For(chat.Home.Provider).Steps(new(chat.File));
        using var stream = ChatFiles.Open(chat.File, out var raw);
        var cut = stream.Length > tail;
        if (cut) stream.Seek(-tail, SeekOrigin.End);
        TokenRecords.EachLine(stream, (line, _) =>
        {
            // The first one begins somewhere in its middle.
            if (cut) { cut = false; return true; }
            if (line.IsEmpty || TokenRecords.Parse(line) is not { } parsed) return true;
            using (parsed)
            {
                var entry = parsed.RootElement;
                if (chat.Home.Provider == Provider.ChatGpt && entry.Field("type").Text() == "event_msg"
                    && entry.Field("payload").Field("type").Text() switch { "task_started" or "turn_started" => true, "task_complete" or "turn_complete" or "turn_aborted" => false, _ => (bool?)null } is { } now)
                    (works, at) = (now, entry.Field("timestamp").Date());
                foreach (var step in steps(entry)) if (Words(step) is { Length: > 0 } words)
                {
                    last.Enqueue(words);
                    if (last.Count > MostSteps) last.Dequeue();
                }
            }
            return true;
        }, default);
        return new(last.ToList(), works, at);
    }

    /// What it does, not what came back from it.
    private static string Words(ChatStep step) => step.Kind switch
    {
        StepKind.Prompt or StepKind.Reply => ClaudeChats.OneLine(step.Text),
        StepKind.Command or StepKind.Change => ClaudeChats.OneLine(step.Name.Length > 0 && step.Text.Length > 0 ? $"{step.Name}: {step.Text}" : step.Name + step.Text),
        StepKind.Thinking => "Thinking",
        _ => "",
    };

    private static DateTimeOffset? StartOf(int id)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(id);
            return process.StartTime;
        }
        // It ended, or belongs to another user.
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    private static List<DateTimeOffset> CodexStarts()
    {
        var starts = new List<DateTimeOffset>();
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("codex"))
            using (process)
                try { starts.Add(process.StartTime); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        return starts;
    }
}
