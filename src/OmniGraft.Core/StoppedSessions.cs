using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>CutOff: its program ended while the agent was at work. AtLimit: the service refused to go on.</summary>
public enum StopKind { CutOff, AtLimit }

/// <summary>A session that stopped in the middle of its work and is open nowhere now. At is when it last wrote something.</summary>
public sealed record StoppedSession(Chat Chat, StopKind Kind, DateTimeOffset At)
{
    /// Why it can't be continued from here, or "".
    public string WhyNot { get; init; } = "";
    /// What begins by itself later in it once it is open, or "".
    public string Later { get; init; } = "";
    /// Where its terminal opens.
    public string Folder { get; init; } = "";
    /// That folder, when it isn't its own one, as that is gone. Otherwise "".
    public string MovedTo => Folder.Length == 0 || Chat.Folder.Length == 0 || Files.Same(Folder, Chat.Folder) ? "" : Folder;
    /// Null when its record doesn't say.
    public PromptCache? Cache { get; init; }
    /// The same stop, so that one that stops again later is another one.
    public string Mark => $"{Chat.Key}|{At.UtcTicks}";
}

/// <summary>Finds the sessions that stopped in the middle. Two things have to be known of each: its record has a turn that began and never ended, and the app's own marks say that nobody
/// has it open. Where one of them can't be told, the session isn't listed. The list and the last look before opening are the same one, from what the files say then. What would go on by itself
/// is for GoesOnRule to say. Nothing in the folders of the apps is written, and nothing is asked of a service.
/// Antigravity is left out: any start of its command can go on with work that was cut short, so nobody could just open it.</summary>
public sealed class StoppedWatch
{
    /// Work that stopped longer ago has been taken up elsewhere or given up.
    public static readonly TimeSpan Reach = TimeSpan.FromDays(7);
    public const string FileName = "stopped.json";
    /// A conversation can be archived without a change to its record, so a list isn't used for longer.
    private static readonly TimeSpan ListLasts = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan Recent = TimeSpan.FromMinutes(5);
    private static readonly int[] Tails = [256 << 10, 4 << 20, 64 << 20];

    private readonly string file;
    private readonly Func<int, DateTimeOffset?> startOf;
    private readonly Func<string, IReadOnlyList<int>?> holdersOf;
    private readonly Func<Provider, IReadOnlyList<(int Id, DateTimeOffset Start)>> runsOf;
    private readonly Func<string, string?> variable;
    private readonly Func<DateTimeOffset> now;
    private readonly Dictionary<string, (long Length, DateTime Written, End End)> ends = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Dictionary<string, Chat> Chats, HashSet<string> Missing, DateTimeOffset At)> lists = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string From, DateTimeOffset? At)> forks = new(StringComparer.OrdinalIgnoreCase);
    private readonly GoesOnRule goesOn;

    /// <param name="root">The folder of OmniGraft, which remembers what the person took off the list.</param>
    public StoppedWatch(string root) : this(root, StartOf, file => FileHolder.All([file]), RunsOf, VariableOf, () => DateTimeOffset.Now) { }

    /// Tests say which processes there are.
    internal StoppedWatch(string root, Func<int, DateTimeOffset?> startOf, Func<string, IReadOnlyList<int>?> holdersOf, Func<Provider, IReadOnlyList<(int Id, DateTimeOffset Start)>> runsOf, Func<string, string?> variable, Func<DateTimeOffset> now) =>
        (file, this.startOf, this.holdersOf, this.runsOf, this.variable, this.now, goesOn) = (Path.Combine(root, FileName), startOf, holdersOf, runsOf, variable, now, new(variable, OptionsOf, now));

    /// The latest first.
    public IReadOnlyList<StoppedSession> Look(IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        var (found, seen, looked) = (new List<StoppedSession>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var copies = new Copies(accounts);
        foreach (var account in accounts)
        {
            cancel.ThrowIfCancellationRequested();
            if (!Has(account) || !seen.Add($"{account.Provider}/{Files.Full(TokenRecords.Home(account))}")) continue;
            // The other accounts are still good.
            try { found.AddRange(Of(account, accounts, copies, looked, cancel)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or GraftException) { }
        }
        foreach (var gone in ends.Keys.Where(f => !looked.Contains(f)).ToList()) ends.Remove(gone);
        var hidden = Hidden();
        return found.Where(s => !hidden.ContainsKey(s.Mark)).OrderByDescending(s => s.At).ToList();
    }

    /// The same look again, right before it is opened. Null when it isn't stopped any more, isn't in the list any more, or that can't be told now.
    private StoppedSession? Now(StoppedSession its, IReadOnlyList<Account> accounts, Copies copies)
    {
        try
        {
            var record = new FileInfo(RecordOf(its.Chat));
            return record.Exists && ChatsOf(its.Chat.Home, [record], default).TryGetValue(record.FullName, out var chat) && Judge(chat, accounts, copies) is { } same && same.Mark == its.Mark ? same : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or GraftException) { return null; }
    }

    /// Opens each of them, and says for each why not, or "". All are asked about before the first one opens, as a start of Grok takes away the marks of its other sessions.
    public IReadOnlyList<string> Continue(IReadOnlyList<StoppedSession> chosen, IReadOnlyList<Account> accounts, Action<Chat> open)
    {
        lists.Clear();
        var copies = new Copies(accounts);
        var fresh = chosen.Select(s => Now(s, accounts, copies)).ToList();
        var opened = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. fresh.Zip(chosen, (its, asked) =>
        {
            if (its is null) return "It wasn’t opened: it went on, was opened or was archived meanwhile, or OmniGraft can’t tell.";
            if (its.WhyNot.Length > 0) return its.WhyNot;
            // The person agreed to what was said beside it.
            if (its.Later != asked.Later) return $"It wasn’t opened, as something changed: {(its.Later.Length > 0 ? its.Later : "Nothing starts by itself in it any more.")} Choose it again if you want it.";
            if (its.Folder != asked.Folder) return $"It wasn’t opened, as it would open in {its.Folder} now. Choose it again if you want it.";
            // A copy in another account has the same ID.
            if (!opened.Add($"{its.Chat.Home.Provider}/{its.Chat.Id}")) return "It was opened already.";
            try { open(its.Chat); return ""; }
            catch (GraftException e) { return e.Message; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return "The terminal couldn’t be opened."; }
        })];
    }

    /// Takes it off the list. When the session stops again later, it is there again.
    public void Hide(StoppedSession its)
    {
        var all = Hidden();
        all[its.Mark] = its.At;
        // One that is too old for the list needs no mark. This one is on it.
        Files.WriteAtomic(file, JsonSerializer.Serialize(all.Where(h => h.Key == its.Mark || now() - h.Value <= Reach).ToDictionary(h => h.Key, h => h.Value)));
    }

    private Dictionary<string, DateTimeOffset> Hidden()
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(file)) ?? [] : []; }
        // Then they are only listed again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// The numbers of programs in Linux say nothing here.
    private static bool Has(Account account) => account is { LimitsOnly: false, IsExport: false, IsPlace: false } && !Wsl.IsPath(account.HomeDir)
        && account.Provider is Provider.Claude or Provider.ChatGpt or Provider.Kimi or Provider.Grok;

    private IEnumerable<StoppedSession> Of(Account account, IReadOnlyList<Account> accounts, Copies copies, HashSet<string> looked, CancellationToken cancel)
    {
        var since = now().UtcDateTime - Reach;
        var recent = Records(account).Where(f => { f.Refresh(); return f.Exists && f.LastWriteTimeUtc >= since; }).ToList();
        looked.UnionWith(recent.Select(f => f.FullName));
        var stopped = recent.Where(f => { cancel.ThrowIfCancellationRequested(); return EndOf(account.Provider, f).Kind is not null; }).ToList();
        if (stopped.Count == 0) yield break;
        var chats = ChatsOf(account, stopped, cancel);
        foreach (var file in stopped)
            if (chats.TryGetValue(file.FullName, out var chat) && Judge(chat, accounts, copies) is { } its) yield return its;
    }

    /// The files in which the turns begin and end. For Grok that is a file beside the conversation.
    private static IEnumerable<FileInfo> Records(Account account) => account.Provider switch
    {
        Provider.Kimi or Provider.Grok => ChatSessions.Folders(account).Select(f => new FileInfo(RecordIn(account.Provider, f.FullName))),
        _ => TokenRecords.Files(account).Select(f => f.File).Where(f => f.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) && !f.FullName.Contains(@"\subagents\", StringComparison.OrdinalIgnoreCase)),
    };
    private static string RecordIn(Provider app, string folder) => app == Provider.Kimi ? Path.Combine(folder, "agents", "main", "wire.jsonl") : Path.Combine(folder, "events.jsonl");
    private static string RecordOf(Chat chat) => chat.Home.Provider == Provider.Grok ? RecordIn(Provider.Grok, Path.GetDirectoryName(chat.File)!) : chat.File;

    /// Listing takes a moment, so it is only done again for a record that is new. Those of helpers are in no list, however often it is read.
    private Dictionary<string, Chat> ChatsOf(Account account, List<FileInfo> wanted, CancellationToken cancel)
    {
        var key = $"{account.Provider}/{TokenRecords.Home(account)}";
        if (lists.TryGetValue(key, out var known) && (now() - known.At).Duration() < ListLasts && known.Chats.Values.All(c => c.Home == account) && wanted.All(f => known.Chats.ContainsKey(f.FullName) || known.Missing.Contains($"{f.FullName}|{f.Length}"))) return known.Chats;
        var chats = new Dictionary<string, Chat>(StringComparer.OrdinalIgnoreCase);
        foreach (var chat in ChatFiles.List(account, cancel).Chats.Where(c => c is { Archived: false, OnlyRead: null, Deleted: null, Version: "", IsKeptCopy: false, CopyOf: null })) chats[RecordOf(chat)] = chat;
        lists[key] = (chats, [.. wanted.Where(f => !chats.ContainsKey(f.FullName)).Select(f => $"{f.FullName}|{f.Length}")], now());
        return chats;
    }

    private StoppedSession? Judge(Chat chat, IReadOnlyList<Account> accounts, Copies copies)
    {
        var record = new FileInfo(RecordOf(chat));
        if (!record.Exists || EndOf(chat.Home.Provider, record) is not { Kind: { } kind } end) return null;
        var at = end.At ?? record.LastWriteTimeUtc;
        // The file can be newer than what is in it, such as one that came from another PC.
        if (now() - at > Reach || !IsClosed(chat, kind, record, at, accounts) || WentOnElsewhere(chat, record, at, accounts, copies)) return null;
        var its = new StoppedSession(chat, kind, at) { Cache = end.Cache };
        var resume = ChatResume.Of(chat);
        if (resume.Refusal is { } why) return its with { WhyNot = why };
        var goes = goesOn.Of(chat, record, resume.Folder);
        return goes.IsOnlyOpened ? its with { Folder = resume.Folder, Later = goes.Text } : its with { WhyNot = goes.Text };
    }

    /// All records of an app in all its accounts, listed once for each look.
    private sealed class Copies(IReadOnlyList<Account> accounts)
    {
        private readonly Dictionary<Provider, IReadOnlyList<(Account Home, FileInfo File)>> all = [];

        public IReadOnlyList<(Account Home, FileInfo File)> Of(Provider app)
        {
            if (all.TryGetValue(app, out var known)) return known;
            return all[app] = [.. accounts.Where(a => a.Provider == app && Has(a)).DistinctBy(a => Files.Full(TokenRecords.Home(a)), StringComparer.OrdinalIgnoreCase).SelectMany(a => Records(a).Select(f => (a, f)))];
        }
    }

    /// Whether a copy of it was taken up after the stop, or may be open. In another account a copy has the same ID, and one that Codex makes names where it is from.
    private bool WentOnElsewhere(Chat chat, FileInfo record, DateTimeOffset at, IReadOnlyList<Account> accounts, Copies copies)
    {
        foreach (var (home, file) in copies.Of(chat.Home.Provider))
        {
            if (file.FullName.Equals(record.FullName, StringComparison.OrdinalIgnoreCase)) continue;
            if (IsNamed(chat.Home.Provider, file, chat.Id))
            {
                file.Refresh();
                if (!file.Exists) continue;
                var end = EndOf(chat.Home.Provider, file);
                if (!end.IsKnown || end.At > at) return true;
                // For Grok the conversation is beside the file with the turns.
                var its = chat with { Home = home, File = chat.Home.Provider == Provider.Grok ? Path.Combine(file.DirectoryName!, Path.GetFileName(chat.File)) : file.FullName };
                if (!Files.Same(TokenRecords.Home(home), TokenRecords.Home(chat.Home)) && !IsClosed(its, end.Kind ?? StopKind.CutOff, file, end.At ?? file.LastWriteTimeUtc, accounts)) return true;
            }
            else if (chat.Home.Provider == Provider.ChatGpt && file.LastWriteTimeUtc > at)
            {
                try { if (ForkOf(file) is { At: { } began } fork && began > at && fork.From.Equals(chat.Id, StringComparison.OrdinalIgnoreCase) && EndOf(Provider.ChatGpt, file).At > at) return true; }
                // It may be the one, and can be read at another look.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return true; }
            }
        }
        return false;
    }

    private static bool IsNamed(Provider app, FileInfo file, string id) => app switch
    {
        Provider.Claude => Path.GetFileNameWithoutExtension(file.Name).Equals(id, StringComparison.OrdinalIgnoreCase),
        Provider.ChatGpt => id.Equals(CodexChats.IdOf(file.Name), StringComparison.OrdinalIgnoreCase),
        Provider.Kimi => id.Equals(file.Directory?.Parent?.Parent?.Name, StringComparison.OrdinalIgnoreCase),
        _ => id.Equals(file.Directory?.Name, StringComparison.OrdinalIgnoreCase),
    };

    /// The first line of a record says it, and never changes.
    private (string From, DateTimeOffset? At) ForkOf(FileInfo file)
    {
        if (forks.TryGetValue(file.FullName, out var known)) return known;
        var (found, hasLine) = (("", (DateTimeOffset?)null), false);
        using var stream = ChatFiles.Open(file.FullName, out _);
        TokenRecords.EachLine(stream, (line, _) =>
        {
            hasLine = true;
            if (line.IsEmpty || TokenRecords.Parse(line) is not { } parsed) return false;
            using (parsed)
                if (parsed.RootElement.Field("type").Text() == "session_meta" && parsed.RootElement.Field("payload") is { } about)
                    found = (about.Field("forked_from_id").Text() ?? "", about.Field("timestamp").Date() ?? parsed.RootElement.Field("timestamp").Date());
            return false;
        }, default);
        // Codex may still be writing it.
        if (hasLine) forks[file.FullName] = found;
        return found;
    }

    /// True only when the app's own marks say so.
    private bool IsClosed(Chat chat, StopKind kind, FileInfo record, DateTimeOffset at, IReadOnlyList<Account> accounts)
    {
        var home = TokenRecords.Home(chat.Home);
        switch (chat.Home.Provider)
        {
            case Provider.Claude:
                // Versions without this folder don't say what is open.
                var folder = Path.Combine(home, "sessions");
                if (!Directory.Exists(folder) || IsKnownOtherwise(folder, chat.Id, kind, at) || ChatResume.IsOpenInClaude(chat, accounts) != false) return false;
                // It isn't known that every kind writes there, such as one in a script. One that ran at the last line and has no file may be at work on it.
                var before = runsOf(Provider.Claude).Where(r => r.Start <= record.LastWriteTimeUtc).ToList();
                return before.Count == 0 || Named(accounts.Append(chat.Home)) is var named && before.All(r => named.Contains(r.Id));
            case Provider.ChatGpt:
                // Older versions make no such file. Then any Codex may have it open.
                var codex = runsOf(Provider.ChatGpt);
                return File.Exists(CodexLock.Of(home, chat.Id)) ? CodexLock.IsOpen(home, chat.Id, record.LastWriteTimeUtc, codex.Select(r => r.Start), now(), holdersOf) == false : codex.Count == 0;
            case Provider.Kimi:
                var held = Path.Combine(home, "locks", "sessions", chat.Id + ".lock");
                // Older versions make no such file, and it can be turned off, also for one terminal alone. Then any Kimi may have it open.
                if (!File.Exists(held) || variable("KIMI_CODE_SESSION_LOCK") is { Length: > 0 }) return runsOf(Provider.Kimi).Count == 0;
                // The same for one that wrote a moment ago, as another terminal may have them turned off. A number of another PC says nothing here.
                if (now().UtcDateTime - record.LastWriteTimeUtc <= Recent && runsOf(Provider.Kimi).Any(r => r.Start <= record.LastWriteTimeUtc)) return false;
                return JsonFields.ReadFile(held) is { } holder && holder.Field("pid").Number() is > 0 && (holder.Field("hostname").Text() is not { } pc || PcName.IsThis(pc)) && !Runs(holder.Field("pid").Number(), holder.Field("startedAt").Number() is > 0 and < 1e14 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null);
            case Provider.Grok:
                // Only sessions with a screen are in this list, and the next start takes out those that ended.
                // Whoever opens a session first notes that its lost turn was interrupted, so one that began after the last line doesn't have it.
                var list = Path.Combine(home, "active_sessions.json");
                var mine = JsonFields.ReadFile(list).Items().Where(s => chat.Id.Equals(s.Field("session_id").Text(), StringComparison.OrdinalIgnoreCase)).ToList();
                if (mine.Any(s => s.Field("pid").Number() is not > 0 || Runs(s.Field("pid").Number(), s.Field("opened_at").Date()))) return false;
                return runsOf(Provider.Grok).All(r => r.Start > record.LastWriteTimeUtc) || mine.Count > 0 && now().UtcDateTime - record.LastWriteTimeUtc > Recent;
            default: return false;
        }
    }

    /// Without a time, any program with that number may be it.
    private bool Runs(double? process, DateTimeOffset? noted) => process is > 0 and < int.MaxValue && startOf((int)process) is { } start && (noted is not { } at || start <= at + TimeSpan.FromSeconds(5));

    /// One that runs and doesn't let itself be looked at, such as one that runs as administrator, counts as there from the beginning.
    private static DateTimeOffset? StartOf(int id)
    {
        try { using var process = Process.GetProcessById(id); return process.StartTime; }
        catch (Win32Exception) { return DateTimeOffset.MinValue; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    /// The programs of Claude Code that say themselves what they have open.
    private static HashSet<int> Named(IEnumerable<Account> accounts) =>
        [.. accounts.Where(a => a is { Provider: Provider.Claude, LimitsOnly: false, IsExport: false }).Select(a => Path.Combine(TokenRecords.Home(a), "sessions")).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.json")).Select(f => int.TryParse(Path.GetFileNameWithoutExtension(f), out var id) ? id : 0)];

    internal static List<(int Id, DateTimeOffset Start)> RunsOf(Provider app)
    {
        var found = new List<(int Id, DateTimeOffset Start)>();
        foreach (var process in Process.GetProcesses())
            using (process)
                if (Is(process) && StartOf(process.Id) is { } start) found.Add((process.Id, start));
        return found;

        bool Is(Process process)
        {
            string name;
            try { name = process.ProcessName.ToLowerInvariant(); }
            catch (InvalidOperationException) { return false; } // It has ended.
            return app switch
            {
                Provider.ChatGpt => name == "codex",
                Provider.Grok => name == "agent-host" || IsNamed(),
                Provider.Kimi => IsNamed() || IsInNode(),
                // The app of Claude has the same name, and its sessions run in the command.
                Provider.Claude => name == "claude" ? FileOf() is not { } file || !ProgramTable.IsForWindows(file) : IsInNode(),
                _ => false,
            };

            // By its file, as others have programs of these names. What can't be read may be it.
            bool IsNamed() => CommandInUse.Named(name) == app && ProcessFile.Of(process) is { } file && CommandInUse.IsOf(app, file) != false;
            // From npm. What can't be read may be it.
            bool IsInNode() => name is "node" or "bun" && (CommandLine.Of(process.Id) is not { } words || ProgramTable.InNode(words) == app);
            string? FileOf()
            {
                try { return process.MainModule?.FileName; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return null; }
            }
        }
    }

    /// Its session was between two turns when it ended, or it runs where our numbers of programs mean nothing.
    private static bool IsKnownOtherwise(string folder, string id, StopKind kind, DateTimeOffset at)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
            if (JsonFields.ReadFile(file) is { } about && id.Equals(about.Field("sessionId").Text(), StringComparison.OrdinalIgnoreCase))
            {
                if (about.Field("pidDomain").Text() is { } domain && !domain.StartsWith("win32", StringComparison.OrdinalIgnoreCase)) return true;
                if (kind == StopKind.CutOff && about.Field("status").Text() == "idle" && about.Field("statusUpdatedAt").Number() is > 0 and < 1e14 and var ms && DateTimeOffset.FromUnixTimeMilliseconds((long)ms) >= at) return true;
            }
        return false;
    }

    private IReadOnlyList<string> OptionsOf(Account account)
    {
        try { return StartOptions.Of(account.Provider, new AccountStarts(Path.GetDirectoryName(file)!).Look(account).Options).Arguments; }
        // Then no terminal opens as this account, and that says why.
        catch (GraftException) { return []; }
    }

    /// Also as saved in Windows, which is what a new tab of Windows Terminal gets.
    private static string? VariableOf(string name) =>
        GoesOnRule.AnyOf(Environment.GetEnvironmentVariable(name), Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User), Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine));

    /// <summary>How a record ends. Kind is null for a turn that is over, and IsKnown false when none begins or ends in what was read.</summary>
    private sealed record End(StopKind? Kind, DateTimeOffset? At, bool IsKnown, PromptCache? Cache = null);

    private End EndOf(Provider app, FileInfo record)
    {
        if (ends.TryGetValue(record.FullName, out var known) && known.Length == record.Length && known.Written == record.LastWriteTimeUtc) return known.End;
        var end = new End(null, null, false);
        try
        {
            foreach (var tail in Tails)
            {
                end = Read(app, record.FullName, tail);
                if (end.IsKnown || record.Length <= tail) break;
            }
        }
        // It is looked at again next time.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return new(null, null, false); }
        ends[record.FullName] = (record.Length, record.LastWriteTimeUtc, end);
        return end;
    }

    private static End Read(Provider app, string path, int tail)
    {
        var turns = TurnReader.For(app);
        using var stream = ChatFiles.Open(path, out _);
        var cut = stream.Length > tail;
        if (cut) stream.Seek(-tail, SeekOrigin.End);
        TokenRecords.EachLine(stream, (line, _) =>
        {
            // The first one begins somewhere in its middle.
            if (cut) { cut = false; return true; }
            if (line.IsEmpty || TokenRecords.Parse(line) is not { } parsed) return true;
            using (parsed) turns.Add(parsed.RootElement);
            return true;
        }, default);
        return new(turns.State switch { TurnState.Open => StopKind.CutOff, TurnState.Limit => StopKind.AtLimit, _ => null }, turns.At, turns.HasSaid, turns.Cache);
    }
}

internal enum TurnState { Unknown, Open, Over, Limit }

/// <summary>Tells from the lines of a record, oldest first, whether its last turn is over.</summary>
internal abstract class TurnReader
{
    public TurnState State { get; protected set; }
    /// Of the last line that said something about it.
    public DateTimeOffset? At { get; protected set; }
    /// Whether any line did.
    public bool HasSaid { get; private set; }
    public virtual PromptCache? Cache => null;
    public abstract void Add(JsonElement line);

    public static TurnReader For(Provider app) => app switch { Provider.Claude => new OfClaude(), Provider.ChatGpt => new OfCodex(), Provider.Kimi => new OfKimi(), Provider.Grok => new OfGrok(), _ => throw new ArgumentOutOfRangeException(nameof(app)) };

    protected void Set(TurnState state, DateTimeOffset? at) => (State, At, HasSaid) = (state, at ?? At, true);

    /// Its records have no line for the end of a turn. It is open while a prompt or the result of a tool has no answer, or a tool that was called has no result.
    private sealed class OfClaude : TurnReader
    {
        private readonly PromptCacheReader cache = new();
        public override PromptCache? Cache => cache.Result;

        public override void Add(JsonElement line)
        {
            cache.Add(line);
            if (line.Field("isSidechain") is { ValueKind: JsonValueKind.True }) return;
            var (at, message) = (line.Field("timestamp").Date(), line.Field("message"));
            switch (line.Field("type").Text())
            {
                case "assistant" when line.Field("isApiErrorMessage") is { ValueKind: JsonValueKind.True }:
                    // The names are those that Claude Code gives its hooks and scripts. Other errors aren't about a limit.
                    Set(line.Field("error").Text() == "rate_limit" ? TurnState.Limit : TurnState.Over, at);
                    break;
                case "assistant" when message.Field("model").Text() == "<synthetic>": Set(TurnState.Over, at); break;
                case "assistant":
                    var calls = message.Field("content").Items().Any(b => b.Field("type").Text() == "tool_use");
                    Set(calls ? TurnState.Open : message.Field("stop_reason").Text() switch { "tool_use" or "pause_turn" => TurnState.Open, null => TurnState.Unknown, _ => TurnState.Over }, at);
                    break;
                case "user" when line.Field("isMeta") is not { ValueKind: JsonValueKind.True } && line.Field("isCompactSummary") is not { ValueKind: JsonValueKind.True }:
                    var content = message.Field("content");
                    var texts = content.Text() is { } one ? [one] : content.Items().Select(b => b.Field("text").Text()).OfType<string>().ToList();
                    if (texts.Any(t => t.TrimStart().StartsWith(AppText.Interrupted, StringComparison.Ordinal))) Set(TurnState.Over, at);
                    else if (content.Items().Any(b => b.Field("type").Text() == "tool_result")) Set(TurnState.Open, at);
                    // A command of the app, or what it said, asks the model nothing.
                    else if (line.Field("origin").Field("kind").Text() is null or "human" && (texts.Count == 0 ? content.Items().Any() : texts.Any(t => AppText.Command(t) is null && !AppText.IsFromApp(t)))) Set(TurnState.Open, at);
                    break;
            }
        }
    }

    /// As its public source writes them: the start and the end of a turn are saved at once, and the end has the error, if there was one.
    private sealed class OfCodex : TurnReader
    {
        public override void Add(JsonElement line)
        {
            var (at, payload) = (line.Field("timestamp").Date(), line.Field("payload"));
            switch (line.Field("type").Text() == "event_msg" ? payload.Field("type").Text() : null)
            {
                case "task_started" or "turn_started": Set(TurnState.Open, at); break;
                case "task_complete" or "turn_complete": Set(payload.Field("error").Field("codex_error_info").Text() == "usage_limit_exceeded" ? TurnState.Limit : TurnState.Over, at); break;
                case "turn_aborted": Set(TurnState.Over, at); break;
                // Its last line, as the start can be hours before.
                default: if (State == TurnState.Open) Set(State, at); break;
            }
        }
    }

    /// As its public source of 2.11.1 writes them. It saves a refusal at a limit like any other error of the service, so that isn't told apart.
    private sealed class OfKimi : TurnReader
    {
        public override void Add(JsonElement line)
        {
            var at = line.Field("time").Number() is > 0 and < 1e14 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : (DateTimeOffset?)null;
            switch (line.Field("type").Text())
            {
                case "turn.prompt": Set(TurnState.Open, at); break;
                case "turn.ended": Set(TurnState.Over, at); break;
                case "turn.cancel" when line.Field("target").Text() != "queued": Set(TurnState.Over, at); break;
                default: if (State == TurnState.Open) Set(State, at); break;
            }
        }
    }

    /// The rule of Grok itself, from its public source: a turn that started and has no end was lost with its program. Why one ended with an error isn't in it.
    private sealed class OfGrok : TurnReader
    {
        public override void Add(JsonElement line)
        {
            var at = line.Field("ts").Date();
            switch (line.Field("type").Text())
            {
                case "turn_started": Set(TurnState.Open, at); break;
                case "turn_ended": Set(TurnState.Over, at); break;
                default: if (State == TurnState.Open) Set(State, at); break;
            }
        }
    }
}
