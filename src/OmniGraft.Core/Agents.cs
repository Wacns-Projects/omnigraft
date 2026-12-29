using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Unknown: the tool doesn't record it, or in words this version doesn't know.</summary>
public enum AgentState { Waiting, Working, Idle, Unknown }

/// <summary>How the end of a session went. Around: OmniGraft was started from it, and would end too.</summary>
public enum StopResult { Stopped, Gone, Around, Failed }

/// <summary>A session that is open now. Since is when it began to wait or stopped, and while it works, when it was last asked something.
/// WaitingFor is in the tool's own words. Steps are the last ones, each on one line. Chat is null until its record is found.</summary>
public sealed record Agent(Account Home, string Id, AgentState State, DateTimeOffset? Since)
{
    public string WaitingFor { get; init; } = "";
    public string Folder { get; init; } = "";
    public IReadOnlyList<string> Steps { get; init; } = [];
    public Chat? Chat { get; init; }
    /// Its turn is over, and only a command it began in the background still runs.
    public bool IsBackground { get; init; }
    /// How long its cached text is kept, for Claude Code. Null while it works, as each reply begins that anew, and when its record doesn't say.
    public PromptCache? Cache { get; init; }
    /// When it last wrote something.
    public DateTimeOffset? Written { get; init; }
    /// 0 when the records don't name it.
    public int Process { get; init; }
    /// When that began, so that another one with its number is told apart. Null when the session's file doesn't say so itself.
    public DateTimeOffset? Started { get; init; }
    /// The program its terminal belongs to, or 0. It can have other sessions too, so it is only good for finding the window and is never ended.
    public int Terminal { get; init; }
    /// For Codex: the server in the background that runs it, or 0 when its terminal does so itself. It can go on without a terminal.
    public int Server { get; init; }
    /// For Codex: it is the one that its terminal shows. False also when that isn't known.
    public bool IsOnScreen { get; init; }
    /// It really is that one, and not only the likeliest. A server also goes on with sessions whose terminal was closed.
    public bool IsSure { get; init; }
    /// For Codex: its last turn ended with a plan, which it asks about.
    public bool HasPlan { get; init; }
    /// When the last turn began, or null when that is too far back.
    internal DateTimeOffset? Began { get; init; }
    /// When its last turn ended with an error, for Grok, whose conversation doesn't say so. Null for the others, and once the next turn began.
    internal DateTimeOffset? Failed { get; init; }
    /// What it would be if it didn't wait, when that is known: a turn can go on meanwhile, or be over already. Also Idle for one whose turn is known to be of an earlier program.
    public AgentState? Otherwise { get; init; }
    /// With the folder, because a copy of the conversation can be open as another account.
    public string Key => $"{Home.Provider}/{Files.Full(TokenRecords.Home(Home)).ToUpperInvariant()}/{Id}";
}

/// <summary>The programs that use an account of Codex, and those of them that run sessions.</summary>
internal sealed record CodexUsers(IReadOnlyList<int> All, IReadOnlyList<int> Running);

/// <summary>Looks at which sessions of Claude Code, Codex, Antigravity, Kimi and Grok are open. It only reads what the tools write by themselves, and asks nothing of them.
/// Claude Code has a small file for each. Codex has none, so its sessions are told from the ends of its records. When one waits is
/// said only by the title that Codex gives its terminal. Used by one thread at a time.</summary>
public sealed partial class AgentWatch
{
    /// One of Codex that has finished stays this long, because nothing tells whether it is still open.
    internal static readonly TimeSpan Finished = TimeSpan.FromHours(1);
    /// A turn of Codex that is still open after this long without a word may belong to one that was closed in the middle of it.
    internal static readonly TimeSpan Doubtful = TimeSpan.FromHours(1);
    private static readonly TimeSpan KeptAfterAProblem = TimeSpan.FromMinutes(1), MayBeWithHelpers = TimeSpan.FromMinutes(10);
    private const int MostSteps = 5;
    private static readonly TimeSpan ListsAgain = TimeSpan.FromMinutes(5), ListsNew = TimeSpan.FromSeconds(5), UsersAgain = TimeSpan.FromSeconds(10), NamesAgain = TimeSpan.FromMinutes(1), AsksAgain = TimeSpan.FromMinutes(1);
    /// Most turns begin within the first of these. A longer look is only taken when it has to be.
    private static readonly int[] Tails = [256 << 10, 4 << 20, 64 << 20];

    private readonly Func<int, DateTimeOffset?> startOf;
    private readonly Func<IReadOnlyList<DateTimeOffset>> codexStarts;
    private readonly Func<DateTimeOffset> now;
    private readonly Func<string, int?> holderOf;
    private readonly Func<string, IReadOnlyList<int>?> holdersOf;
    private readonly Func<int, string?> titleOf;
    private readonly Func<Account, CodexUsers?> usersOf;
    private readonly Func<Account, IReadOnlyList<int>> serversOf;
    /// The last title of each terminal. When it can't be read for a moment, it is still that one.
    private readonly Dictionary<int, (DateTimeOffset Start, string Title)> titles = [];
    private readonly Dictionary<string, (string Stamp, DateTimeOffset At, CodexUsers Users)> users = [];
    /// The program that has a session of Codex open, or 0. Asking takes a moment, so it is done again only when that may have changed.
    private readonly Dictionary<string, (int Holder, DateTimeOffset? Start, bool Works, DateTimeOffset? Began, DateTimeOffset? Written)> holders = new(StringComparer.OrdinalIgnoreCase);
    /// Whether a session of Codex that seems to be at work was open, by the file it holds.
    private readonly Dictionary<string, (bool IsOpen, DateTimeOffset? Written, string Runs, DateTimeOffset At)> asked = new(StringComparer.OrdinalIgnoreCase);
    /// Since when a session of Codex waits, as its title doesn't say.
    private readonly Dictionary<string, DateTimeOffset> waits = [];
    private readonly Dictionary<string, (DateTimeOffset At, Dictionary<string, Chat> Chats)> lists = [];
    /// What a list didn't have, such as helpers. Looking for it again would find nothing.
    private readonly HashSet<string> missing = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Name, DateTimeOffset At)> renamed = [];
    /// What was read last, for a moment in which a file can't be.
    private readonly Dictionary<string, JsonElement> abouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTimeOffset At, IReadOnlyList<Agent> Agents)> last = [];
    private readonly Dictionary<string, (long Length, DateTime Written, End End)> ends = new(StringComparer.OrdinalIgnoreCase);
    private string codexRuns = "";
    private readonly HashSet<string> looked = new(StringComparer.OrdinalIgnoreCase);

    public AgentWatch() : this(StartOf, CodexStarts, () => DateTimeOffset.Now, FileHolder.Of,
        // A program without a window can have a console all the same, with its own path for a title.
        process => ConsoleHelper.Shared?.Ask(process) is { Window: not 0, Title: var title } ? title : null, UsersOf, ServersOf, file => FileHolder.All([file])) { }

    /// Tests say which processes there are.
    internal AgentWatch(Func<int, DateTimeOffset?> startOf, Func<IReadOnlyList<DateTimeOffset>> codexStarts, Func<DateTimeOffset> now,
        Func<string, int?>? holderOf = null, Func<int, string?>? titleOf = null, Func<Account, CodexUsers?>? usersOf = null, Func<Account, IReadOnlyList<int>>? serversOf = null, Func<string, IReadOnlyList<int>?>? holdersOf = null) =>
        (this.startOf, this.codexStarts, this.now, this.holderOf, this.titleOf, this.usersOf, this.serversOf, this.holdersOf) = (startOf, codexStarts, now, holderOf ?? (_ => null), titleOf ?? (_ => null), usersOf ?? (_ => null), serversOf ?? (_ => []), holdersOf ?? (_ => null));

    /// Those that wait first, then those at work, each with the latest first.
    public IReadOnlyList<Agent> Look(IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        var (found, seen) = (new List<Agent>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var starts = codexStarts();
        codexRuns = string.Join(',', starts.Select(s => s.UtcTicks).Order());
        looked.Clear();
        foreach (var account in accounts)
        {
            cancel.ThrowIfCancellationRequested();
            // The numbers of programs in Linux say nothing here.
            if (Wsl.IsPath(account.HomeDir)) continue;
            // Two entries can use one folder.
            var key = $"{account.Provider}/{Files.Full(TokenRecords.Home(account))}";
            if (!AppParts.ShowsSessions(account.Provider) || !seen.Add(key)) continue;
            try
            {
                var its = account.Provider switch { Provider.Claude => OfClaude(account, accounts, cancel).ToList(), Provider.ChatGpt => OfCodex(account, starts, cancel), Provider.Antigravity => OfAntigravity(account, cancel), _ => OfKimiOrGrok(account, cancel) };
                last[key] = (now(), its);
                found.AddRange(its);
            }
            // The other accounts are still good, and this one's sessions didn't all end at once.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { if (last.TryGetValue(key, out var was) && now() - was.At < KeptAfterAProblem) found.AddRange(was.Agents); }
        }
        foreach (var gone in ends.Keys.Where(f => !looked.Contains(f)).ToList()) ends.Remove(gone);
        foreach (var gone in turns.Keys.Where(f => !looked.Contains(f)).ToList()) turns.Remove(gone);
        foreach (var old in asked.Where(a => (now() - a.Value.At).Duration() >= AsksAgain).Select(a => a.Key).ToList()) asked.Remove(old);
        return found.DistinctBy(a => a.Key).OrderBy(a => a.State).ThenByDescending(a => a.Since ?? DateTimeOffset.MinValue).ToList();
    }

    private IEnumerable<Agent> OfClaude(Account account, IReadOnlyList<Account> accounts, CancellationToken cancel)
    {
        var folder = Path.Combine(TokenRecords.Home(account), "sessions");
        // Never through a link, which could lead into another account. The usual account's own folder may have been moved with one.
        if (!Directory.Exists(folder) || !account.IsDefault && (Files.IsLink(folder) || Files.IsLink(TokenRecords.Home(account)))) yield break;
        var open = new List<(JsonElement About, string Id, int Process, DateTimeOffset? Started)>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.json", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            if (ReadAbout(file.FullName) is { } about && !IsSpare(about) && about.Field("sessionId").Text() is { } id && about.Field("pid").Number() is > 0 and < int.MaxValue and var pid
                // A file can outlive its process, whose number another one may have by now.
                && IsFromHere(about) && startOf((int)pid) is { } started && started <= At(about, "updatedAt", "startedAt") + TimeSpan.FromSeconds(5)
                && (long.TryParse(about.Field("procStart").Text(), out var begun) ? started.ToFileTime() == begun : (bool?)null) is not false and var isSure) open.Add((about, id, (int)pid, isSure == true ? started : null));
        // One without a record yet gets one when it is asked something, and then its state changes.
        var chats = ChatsOf(account, open.Select(o => (o.Id, $"{o.About.Field("statusUpdatedAt").Number()}")), cancel);
        // An account can continue a conversation of another one, whose folder then has the record.
        var elsewhere = open.Where(o => !chats.ContainsKey(o.Id)).Select(o => o.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (elsewhere.Count > 0) chats = new(chats, StringComparer.OrdinalIgnoreCase);
        foreach (var other in accounts.Where(a => a is { Provider: Provider.Claude, LimitsOnly: false } && !Files.Same(TokenRecords.Home(a), TokenRecords.Home(account)) && !Wsl.IsPath(a.HomeDir)))
            foreach (var id in elsewhere.Where(i => !chats.ContainsKey(i) && ChatResume.IsId(i) && ClaudeChats.Has(other, i)).ToList())
                if (ChatsOf(other, [(id, "")], cancel).TryGetValue(id, out var its)) chats[id] = its;
        foreach (var (about, id, process, started) in open)
        {
            var state = about.Field("status").Text() switch { "busy" or "shell" => AgentState.Working, "waiting" => AgentState.Waiting, "idle" => AgentState.Idle, _ => AgentState.Unknown };
            var chat = chats.GetValueOrDefault(id);
            yield return new(account, id, state, state == AgentState.Working ? At(about, "promptedAt", "statusUpdatedAt") : At(about, "statusUpdatedAt"))
            {
                WaitingFor = state == AgentState.Waiting ? ClaudeChats.OneLine(about.Field("waitingFor").Text() ?? "") : "", Folder = about.Field("cwd").Text() ?? "",
                IsBackground = about.Field("status").Text() == "shell", Process = process, Started = started, Chat = chat, Steps = chat is null ? [] : EndOf(chat).Steps, Cache = chat is null || state == AgentState.Working ? null : EndOf(chat).Cache, Written = Later(At(about, "updatedAt"), chat, state == AgentState.Working),
            };
        }

        DateTimeOffset? Later(DateTimeOffset? at, Chat? chat, bool works)
        {
            if (chat is null) return at;
            DateTimeOffset written = File.GetLastWriteTimeUtc(chat.File);
            var latest = at > written ? at.Value : written;
            // Its helpers can be at work for hours while it only waits for them.
            var helpers = Path.Combine(Path.ChangeExtension(chat.File, null), "subagents");
            if (works && now() - latest > MayBeWithHelpers && Directory.Exists(helpers) && !Files.IsLink(helpers))
                foreach (var helper in new DirectoryInfo(helpers).EnumerateFiles("*.jsonl", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    if (helper.LastWriteTimeUtc > latest.UtcDateTime) latest = helper.LastWriteTimeUtc;
            return latest;
        }
        // A folder can be shared with Linux or a container, whose processes have numbers of their own.
        static bool IsFromHere(JsonElement about) => about.Field("pidDomain").Text() is not { } domain || domain.StartsWith("win32", StringComparison.OrdinalIgnoreCase);
        // Prepared for later, or at work for Claude Code itself.
        static bool IsSpare(JsonElement about) => about.Field("spare") is { ValueKind: JsonValueKind.True } || about.Field("parkedJobId").Text() is { Length: > 0 } || about.Field("kind").Text() is "daemon" or "daemon-worker";
        static DateTimeOffset? At(JsonElement about, params string[] names) =>
            names.Select(n => about.Field(n).Number()).FirstOrDefault(n => n is > 0 and < 1e14) is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;
    }

    private List<Agent> OfCodex(Account account, IReadOnlyList<DateTimeOffset> starts, CancellationToken cancel)
    {
        // No Codex runs, so nothing of it does.
        if (starts.Count == 0) return WithTitles(account, [], cancel);
        // While Codex has a file open, the list of a folder goes on naming its old time, so each is asked itself.
        var recent = TokenRecords.Files(account).Where(f => { f.File.Refresh(); return f.File.Exists; }).Where(f => f.File.Name.EndsWith(".jsonl") && f.File.LastWriteTimeUtc > now().UtcDateTime - TimeSpan.FromDays(1)
            // What was cut off when Codex ended is still open in its record.
            && starts.Any(s => s.UtcDateTime <= f.File.LastWriteTimeUtc)).Select(f => f.File).ToList();
        if (recent.Count == 0) return WithTitles(account, [], cancel);
        // A new record may not have been readable yet, so one that has grown to twice its size is looked for again. Helpers are never found, however often.
        var chats = ChatsOf(account, recent.Select(f => (f.FullName, StampOf(f))), cancel);
        var (found, isNew) = (new List<Agent>(), false);
        foreach (var file in recent)
        {
            // Helpers aren't among the chats.
            if (!chats.TryGetValue(file.FullName, out var chat)) { isNew |= !missing.Contains($"{file.FullName}/{StampOf(file)}"); continue; }
            var end = EndOf(chat);
            if (end.Works is not { } works) continue;
            var agent = new Agent(account, chat.Id, !works ? AgentState.Idle : now().UtcDateTime - file.LastWriteTimeUtc > Doubtful ? AgentState.Unknown : AgentState.Working, end.At) { Folder = chat.Folder, Chat = chat, Steps = end.Steps, Written = file.LastWriteTimeUtc, Began = end.Began, HasPlan = !works && end.HasPlan };
            // Its Codex was ended in the middle of the turn, and another one runs on.
            if (works && IsClosed(account, agent, starts)) continue;
            // One that is still open can ask something long after its turn, such as for a helper.
            if (works || !(now() - end.At > Finished) || HolderOf(LockOf(account, chat.Id), agent, cancel) > 0) found.Add(agent);
        }
        return WithTitles(account, found, cancel, isNew);

        static string StampOf(FileInfo file) => $"{System.Numerics.BitOperations.Log2((ulong)file.Length)}";
    }

    /// While Codex needs the person, it says so in the title of its terminal. That holds for a permission and for a question, also of a helper after
    /// the turn has ended, and for a question that doesn't stop the work. No such title proves nothing: it can be turned off or not be there.
    internal static bool Asks(string? title) => title is not null && Signs.Any(s => title.StartsWith(s, StringComparison.Ordinal) && title.Length > s.Length);
    // Not only the words, which can be the name of the folder. The dot is the same sign while it blinks.
    private static readonly string[] Signs = ["[ ! ] Action Required | ", "[ . ] Action Required | "];

    /// IsNew: there is a record that nobody has looked into yet, which can be of a session that isn't among those found.
    private List<Agent> WithTitles(Account account, List<Agent> found, CancellationToken cancel, bool isNew = false)
    {
        var all = found.Select(a => a with { Terminal = HolderOf(LockOf(account, a.Id), a, cancel) }).ToList();
        var (asking, shown, sure, unsure, moved) = (new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new Dictionary<string, (int Server, int Terminal)>());
        foreach (var its in all.Where(a => a.Terminal > 0).GroupBy(a => a.Terminal).ToList())
            if (TitleOf(its.Key) is { } title)
            {
                var top = OnTop(its);
                shown.Add(top);
                sure.Add(top);
                if (Asks(title)) asking.Add(top);
            }
            // What else has no title, such as the ChatGPT app, says nothing.
            else if (serversOf(account).Contains(its.Key)) InServer(its.Key, its.ToList());
        all = all.Select(a => moved.TryGetValue(a.Key, out var its) ? a with { Server = its.Server, Terminal = its.Terminal } : a).ToList();
        var mine = new Agent(account, "", default, null).Key;
        foreach (var gone in waits.Keys.Where(k => k.StartsWith(mine, StringComparison.Ordinal) && !asking.Contains(k)).ToList()) waits.Remove(gone);
        foreach (var key in asking) waits.TryAdd(key, now().ToUniversalTime());
        return all.Where(a => asking.Contains(a.Key) || a.State != AgentState.Idle || now() - a.Since <= Finished)
            .Select(a => a with { IsOnScreen = shown.Contains(a.Key), IsSure = sure.Contains(a.Key) }).Select(a => !asking.Contains(a.Key) ? a : a with { State = AgentState.Waiting, Since = waits[a.Key], WaitingFor = unsure.Contains(a.Key) ? Phrase.Of("a permission or an answer, here or in another session") : Phrase.Of("a permission or an answer"), Otherwise = a.State }).ToList();

        // A terminal has one title, but after /new also the sessions from before. The one at work is on screen, or else the last one.
        static IEnumerable<Agent> InOrder(IEnumerable<Agent> its) => its.OrderBy(a => a.State == AgentState.Idle).ThenByDescending(a => a.Since ?? DateTimeOffset.MinValue);
        static string OnTop(IEnumerable<Agent> its) => InOrder(its).First().Key;

        // Started in a terminal, Codex runs its sessions in a server that all terminals of the account share. Only its terminals have titles, and which
        // session each shows is told from the project in them, and from the name of the conversation when it has one.
        void InServer(int server, List<Agent> its)
        {
            foreach (var agent in its) moved[agent.Key] = (server, 0);
            if (TerminalsOf(account, server) is not { } ids) { asking.UnionWith(its.Select(a => a.Key).Where(waits.ContainsKey)); return; }
            var terminals = ids.Select(id => (Id: id, Title: TitleOf(id))).Where(t => t.Title is not null).Select(t => (t.Id, Asks: Asks(t.Title), IsBusy: Works(t.Title!) || Asks(t.Title), Said: PartsOf(t.Title!))).ToList();
            var projects = its.ToLookup(a => Cut(ProjectOf(a.Folder)), StringComparer.OrdinalIgnoreCase);
            foreach (var project in terminals.GroupBy(t => t.Said.Project, StringComparer.OrdinalIgnoreCase))
            {
                var left = project.ToList();
                // Others that a terminal has open are from before /new, or from one that was closed.
                if (left is [var only]) foreach (var agent in projects[project.Key]) moved[agent.Key] = (server, only.Id);
                var here = projects[project.Key].ToList();
                // The title can be one the person chose, without the project. Then it is one of those that no other terminal shows.
                if (here.Count == 0)
                {
                    Wait(its.Where(a => terminals.All(t => !IsIn(a, t.Said.Project))).ToList(), left.Count(t => t.Asks));
                    continue;
                }
                var (named, lost) = (new HashSet<string>(), 0);
                foreach (var same in project.Where(t => t.Said.Name.Length > 0).GroupBy(t => t.Said.Name))
                {
                    left.RemoveAll(t => t.Said.Name == same.Key);
                    var called = here.Where(a => IsCalled(a, same.Key)).ToList();
                    named.UnionWith(called.Select(a => a.Key));
                    if (called.Count == 0)
                    {
                        // Codex names a conversation after its first turn, or the person does, so the names are read again. One that is still unknown can be an old one just opened.
                        ReadNamesAgain(account, same.Key);
                        lost += same.Count(t => t.Asks);
                    }
                    else if (same.ToList() is [var one] && (called.Count == 1 || project.Count() == 1)) Top(called, one.Id, one.Asks, called is [var match] && (one.IsBusy || match.State == AgentState.Idle));
                    else Wait(called, same.Count(t => t.Asks));
                }
                var ones = here.Where(a => !named.Contains(a.Key)).ToList();
                // Without a name, a terminal looks like the closed one of a session that goes on. It is sure only when the terminal was there before
                // the turn, is at work too, and nothing else can be meant.
                if (left is [var last] && project.Count() == 1) Top(ones, last.Id, last.Asks, last.IsBusy && !isNew && ones is [{ State: not AgentState.Idle, Began: { } began }] && startOf(last.Id) <= began);
                else Wait(ones, left.Count(t => t.Asks) + lost, lost > 0);
            }
        }

        bool IsIn(Agent agent, string project) => Cut(ProjectOf(agent.Folder)).Equals(project, StringComparison.OrdinalIgnoreCase);

        // One terminal can only show one of these.
        void Top(List<Agent> ones, int terminal, bool asks, bool isSure)
        {
            var top = OnTop(ones);
            moved[top] = (moved[top].Server, terminal);
            shown.Add(top);
            if (isSure) sure.Add(top);
            if (asks) asking.Add(top);
            if (asks && ones.Count > 1 && ones.Count(a => a.State != AgentState.Idle) != 1) unsure.Add(top);
        }

        // Which of these the terminals show isn't known, so none is on screen, and all at work may be the one that waits.
        void Wait(List<Agent> ones, int askers, bool isOther = false)
        {
            if (askers == 0 || ones.Count == 0) return;
            // One whose turn is over can still ask for a helper, so there are at least as many as terminals that ask.
            var may = InOrder(ones).Take(Math.Max(askers, ones.Count(a => a.State != AgentState.Idle))).Select(a => a.Key).ToList();
            asking.UnionWith(may);
            if (isOther || ones.Count > askers) unsure.UnionWith(may);
        }
    }

    /// Soon for a name that is new in a title, and seldom for one that stays unknown.
    private void ReadNamesAgain(Account account, string name)
    {
        var home = TokenRecords.Home(account);
        if (renamed.TryGetValue(home, out var last) && now() - last.At < (last.Name == name ? NamesAgain : UsersAgain)) return;
        renamed[home] = (name, now());
        lists.Remove($"{account.Provider}/{home}");
    }

    private string? TitleOf(int process)
    {
        if (startOf(process) is not { } start) return titleOf(process);
        if (titleOf(process) is { } title) titles[process] = (start, title);
        return titles.TryGetValue(process, out var last) && last.Start == start ? last.Title : null;
    }

    /// The turning sign that Codex puts before a title while the session it shows is at work.
    private static bool Works(string title) => title is [>= '\u2800' and <= '\u28FF', ' ', ..];

    /// What Codex writes in a title: the name of the conversation, when it has one, and last the project.
    internal static (string Name, string Project) PartsOf(string title)
    {
        title = Signs.FirstOrDefault(s => title.StartsWith(s, StringComparison.Ordinal)) is { } sign ? title[sign.Length..] : title;
        // While it works, a turning sign is before it, and another one is there in place of a name that Codex is making.
        while (Works(title)) title = title[2..].TrimStart(' ', '|');
        return title.LastIndexOf(" | ", StringComparison.Ordinal) is >= 0 and var at ? (title[..at].Trim(), title[(at + 3)..].Trim()) : ("", title.Trim());
    }

    /// Codex shortens what is too long for a title.
    private static bool IsCalled(Agent agent, string name) => agent.Chat is { } chat && ClaudeChats.OneLine(chat.Title) is var its
        && (name.EndsWith("...") ? its.StartsWith(name[..^3].TrimEnd(), StringComparison.Ordinal) : its == name);
    private static string Cut(string project) => new System.Globalization.StringInfo(project) is { LengthInTextElements: > 24 } much ? much.SubstringByTextElements(0, 21) + "..." : project;

    /// Codex passes over an empty one.
    private static bool IsRepository(string git) => File.Exists(git) || File.Exists(Path.Combine(git, "HEAD"));

    /// The nearest folder that Git knows, or else the folder itself.
    internal static string ProjectOf(string folder)
    {
        try
        {
            if (!Path.IsPathFullyQualified(folder)) return "";
            var its = new DirectoryInfo(Path.TrimEndingDirectorySeparator(folder));
            for (var up = its; up is not null; up = up.Parent) if (IsRepository(Path.Combine(up.FullName, ".git"))) return up.Name;
            return its.Name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    }

    /// The programs that use the account and run no session themselves. Asked again when a Codex began or ended, and after some seconds because one takes a moment to begin.
    private IReadOnlyList<int>? TerminalsOf(Account account, int server)
    {
        var (key, time) = (TokenRecords.Home(account), now());
        if (!users.TryGetValue(key, out var known) || known.Stamp != codexRuns || time - known.At >= UsersAgain)
        {
            if (usersOf(account) is not { } found) return null;
            // Another program began to run sessions, which can be one that the server had until now.
            if (known.Users is { } old && found.Running.Except(old.Running).Any(p => p != server))
                foreach (var file in holders.Where(h => h.Value.Holder == server).Select(h => h.Key).ToList()) holders.Remove(file);
            users[key] = known = (codexRuns, time, found);
        }
        return known.Users.All.Except(known.Users.Running).Where(id => id != server).ToList();
    }

    /// Codex keeps its list of waiting messages open for as long as it runs, and each session's own file where the session runs.
    private static CodexUsers? UsersOf(Account account)
    {
        var (home, locks) = (TokenRecords.Home(account), Path.GetDirectoryName(LockOf(account, "x"))!);
        var list = Path.Combine(home, "queue_1.sqlite");
        if (!File.Exists(list)) return new([], []);
        return FileHolder.All([list]) is { } all && FileHolder.All(Directory.Exists(locks) ? Directory.GetFiles(locks, "*.lock") : []) is { } run ? new(all, run) : null;
    }

    /// The server writes down its number when it begins, in one of two files.
    internal static IEnumerable<(int Id, string File)> ServerFilesOf(Account account) => new[] { "daemon.pid", "app-server.pid" }
        .Select(f => Path.Combine(TokenRecords.Home(account), "app-server-daemon", f))
        .Select(f => (Id: JsonFields.ReadFile(f)?.Field("pid").Number(), File: f))
        .Where(s => s.Id is > 0 and < int.MaxValue).Select(s => ((int)s.Id!, s.File));

    private static IReadOnlyList<int> ServersOf(Account account) => ServerFilesOf(account).Select(s => s.Id).ToList();

    internal static string LockOf(Account account, string id) => LockOf(TokenRecords.Home(account), id);
    internal static string LockOf(string home, string id) => CodexLock.Of(home, id);

    /// Asking takes a moment. A program can also let go of a session and run on, so what was said doesn't hold for long.
    private bool IsClosed(Account account, Agent agent, IReadOnlyList<DateTimeOffset> starts)
    {
        var file = LockOf(account, agent.Id);
        if (asked.TryGetValue(file, out var known) && (known.IsOpen || known.Written == agent.Written) && known.Runs == codexRuns && (now() - known.At).Duration() < AsksAgain) return !known.IsOpen;
        asked.Remove(file);
        if (CodexLock.IsOpen(TokenRecords.Home(account), agent.Id, agent.Written, starts, now(), holdersOf) is not { } isOpen) return false;
        asked[file] = (isOpen, agent.Written, codexRuns, now());
        return !isOpen;
    }

    private int HolderOf(string file, Agent agent, CancellationToken cancel)
    {
        var works = agent.State != AgentState.Idle;
        // Nobody can go on with it without writing, and another program can only do so with a new turn.
        if (holders.TryGetValue(file, out var known) && (known.Holder > 0 ? startOf(known.Holder) == known.Start && (known.Works || !works) && (agent.Began ?? known.Began) == known.Began : known.Written == agent.Written))
        {
            holders[file] = known with { Works = works, Written = agent.Written };
            return known.Holder;
        }
        cancel.ThrowIfCancellationRequested();
        if (holderOf(file) is not { } holder) return known.Holder;
        holders[file] = (holder, holder > 0 ? startOf(holder) : null, works, agent.Began, agent.Written);
        return holder;
    }

    /// It is written anew again and again, and a look can come in the middle of that.
    private JsonElement? ReadAbout(string file)
    {
        if (JsonFields.ReadFile(file) is { } about) return abouts[file] = about;
        return abouts.TryGetValue(file, out var was) ? was : null;
    }

    /// The chats of an account by their id and file. Listing them takes a moment, so it is only done again for a new one or after a while.
    /// Stamp changes when one that wasn't there may be there now.
    private Dictionary<string, Chat> ChatsOf(Account account, IEnumerable<(string Name, string Stamp)> wanted, CancellationToken cancel)
    {
        var (key, time) = ($"{account.Provider}/{TokenRecords.Home(account)}", now());
        var all = wanted.ToList();
        if (lists.TryGetValue(key, out var known) && time - known.At < (all.All(w => known.Chats.ContainsKey(w.Name) || missing.Contains($"{w.Name}/{w.Stamp}")) ? ListsAgain : ListsNew)) return known.Chats;
        var chats = new Dictionary<string, Chat>(StringComparer.OrdinalIgnoreCase);
        foreach (var chat in ChatFiles.List(account, cancel).Chats) (chats[chat.Id], chats[chat.File]) = (chat, chat);
        lists[key] = (time, chats);
        foreach (var (name, stamp) in all) if (!chats.ContainsKey(name)) missing.Add($"{name}/{stamp}");
        return chats;
    }

    /// <summary>What the last lines of a record say. Works is null when no turn begins or ends in them.</summary>
    private sealed record End(IReadOnlyList<string> Steps, bool? Works, DateTimeOffset? At, DateTimeOffset? Began = null, bool HasPlan = false, PromptCache? Cache = null);

    private End EndOf(Chat chat)
    {
        try
        {
            looked.Add(chat.File);
            var file = new FileInfo(chat.File);
            var before = ends.TryGetValue(chat.File, out var known) ? known : default;
            if (before.End is { } same && before.Length == file.Length && before.Written == file.LastWriteTimeUtc) return same;
            var end = Read(chat, Tails[0]);
            // The last line can be longer than that.
            if (end.Steps.Count == 0 && file.Length > Tails[0]) end = Read(chat, Tails[1]);
            // Only Codex records say when a turn begins and ends. When none did in what was added since, it is as it was.
            if (chat.Home.Provider == Provider.ChatGpt && end.Works is null)
                if (before.End is { } was && file.Length >= before.Length && file.Length - before.Length < Tails[0] / 2) end = end with { Works = was.Works, At = was.At, Began = was.Began, HasPlan = end.HasPlan || was.HasPlan };
                else foreach (var more in Tails.Skip(1).TakeWhile(_ => end.Works is null)) if (file.Length > Tails[0]) end = Read(chat, more);
            ends[chat.File] = (file.Length, file.LastWriteTimeUtc, end);
            return end;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return new([], null, null); }
    }

    private static End Read(Chat chat, int tail)
    {
        var (last, works, at, began, plan) = (new Queue<string>(), (bool?)null, (DateTimeOffset?)null, (DateTimeOffset?)null, false);
        var steps = ChatReader.For(chat.Home).Steps(new(chat.File));
        var cache = chat.Home.Provider == Provider.Claude ? new PromptCacheReader() : null;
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
                cache?.Add(entry);
                if (chat.Home.Provider == Provider.ChatGpt && entry.Field("type").Text() == "event_msg"
                    && entry.Field("payload").Field("type").Text() switch { "task_started" or "turn_started" => true, "task_complete" or "turn_complete" or "turn_aborted" => false, _ => (bool?)null } is { } now)
                {
                    (works, at, plan) = (now, entry.Field("timestamp").Date(), plan && !now);
                    if (now) began = at;
                }
                else if (chat.Home.Provider == Provider.ChatGpt && entry.Field("payload").Field("item").Field("type").Text() == "Plan") plan = true;
                foreach (var step in steps(entry)) if (Words(step) is { Length: > 0 } words)
                {
                    last.Enqueue(words);
                    if (last.Count > MostSteps) last.Dequeue();
                }
            }
            return true;
        }, default);
        return new(last.ToList(), works, at, began, plan, cache?.Result);
    }

    /// What it does, not what came back from it.
    private static string Words(ChatStep step) => step.Kind switch
    {
        StepKind.Prompt or StepKind.Reply => ClaudeChats.OneLine(step.Text),
        StepKind.Command or StepKind.Change => ClaudeChats.OneLine(step.Name.Length > 0 && step.Text.Length > 0 ? $"{step.Name}: {step.Text}" : step.Name + step.Text),
        StepKind.Thinking => Phrase.Of("Thinking", "what an agent does"),
        _ => "",
    };

    /// Ends the program of a session and what it started. The conversation stays.
    public static StopResult Stop(Agent agent)
    {
        if (agent.Process <= 0 || agent.Started is null) return StopResult.Failed;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(agent.Process);
            if (process.StartTime != agent.Started) return StopResult.Gone;
            try { process.Kill(entireProcessTree: true); }
            // .NET refuses when this program is below that one, and then nothing was ended.
            catch (InvalidOperationException) when (!process.HasExited) { return StopResult.Around; }
            // Only something it started may be left.
            catch (Exception e) when (e is AggregateException or Win32Exception or InvalidOperationException) { }
            return process.WaitForExit(2000) ? StopResult.Stopped : StopResult.Failed;
        }
        catch (ArgumentException) { return StopResult.Gone; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return StopResult.Failed; }
    }

    internal static DateTimeOffset? StartOf(int id)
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
