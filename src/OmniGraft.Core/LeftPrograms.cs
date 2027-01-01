using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Which program it is. Windows gives a number again, so the time it began belongs to it.</summary>
public readonly record struct ProgramId(int Number, DateTimeOffset Started);

/// <summary>One of the programs that go together. Script is only the name of a file that it runs, never what else it was started with.</summary>
public sealed record LeftPart(ProgramId Id, string Name, string Script)
{
    /// Such as "node (vite.js)".
    public string Called => Script.Length > 0 ? $"{Name} ({Script})" : Name;
}

/// <summary>A program that still runs although the session of an agent that started it has ended, with what it started itself.</summary>
public sealed record LeftProgram(ProgramId Id, Provider App)
{
    /// Itself first. All of these end when it is stopped.
    public required IReadOnlyList<LeftPart> Parts { get; init; }
    public string Folder { get; init; } = "";
    /// "" when it isn't known which session it was.
    public string Session { get; init; } = "";
    public string Title { get; init; } = "";
    /// Null when it isn't known, or the account is gone.
    public Account? Home { get; init; }
    public long Memory { get; init; }
    public IReadOnlyList<int> Ports { get; init; } = [];
    /// Why it can't be stopped here, or "".
    public string WhyNot { get; init; } = "";
    /// Apps that are open, and of which nobody can say whether they use it. Only for one that can be stopped.
    public IReadOnlyList<string> MayBeUsedBy { get; init; } = [];
    /// What a question says first, or "".
    public string Doubt => MayBeUsedBy.Count switch
    {
        0 => "", 1 => Phrase.Of($"{MayBeUsedBy[0]} is open. OmniGraft can’t see whether it uses this."),
        _ => Phrase.Of($"{string.Join(Phrase.Comma, MayBeUsedBy.SkipLast(1))} and {MayBeUsedBy[^1]} are open. OmniGraft can’t see whether they use this."),
    };
    /// What another question begins with, when this has come in place of the one that was agreed to.
    public string News(LeftProgram before) => MayBeUsedBy.Except(before.MayBeUsedBy).Any() && Parts.All(p => before.Parts.Any(b => b.Id == p.Id)) ? Phrase.Of("An app was opened since.") : Phrase.Of("More has come in since that would end too.");
    /// Short, for a list. A question names all of them.
    public string Called => Short(p => p.Called);
    public string Short(Func<LeftPart, string> called) => Parts.Select(called).Distinct().ToList() is { Count: > 3 } many ? $"{string.Join(Phrase.Comma, many.Take(3))} +{many.Count - 3}" : string.Join(Phrase.Comma, Parts.Select(called).Distinct());
    /// Every one that would end, those of the same name together.
    public IReadOnlyList<string> Each(Func<LeftPart, string> called) => [.. Parts.GroupBy(called).Select(g => g.Count() > 1 ? Phrase.Count(g.Count(), $"{g.Key} (1 time)", $"{g.Key} ({g.Count():count} times)") : g.Key)];
}

/// <summary>Changed: something has come in that the question didn't name, so nothing was ended.</summary>
public enum LeftEnd { Stopped, Gone, Refused, Partly, Changed }

/// <summary>Why is said for Refused. Still is what goes on although it was to end, or began just then. Now is what to ask about when it has changed.</summary>
public sealed record LeftResult(LeftEnd End, string Why = "", IReadOnlyList<LeftPart>? Still = null, LeftProgram? Now = null);

/// <summary>A line of Windows' own list of programs. Worked is how long it kept a processor busy since it began, in ticks.</summary>
internal sealed record ProgramNow(ProgramId Id, int Parent, string Name, long Memory, long Worked = 0);

/// <summary>What is only looked up for the few programs it matters for. Nothing of what a program was started with is kept but this.</summary>
/// <param name="WhyNot">Why this person's OmniGraft may not end it, or "".</param>
/// <param name="IsTyped">A shell or another program that waits for what somebody types.</param>
/// <param name="IsHeadless">A browser that was started to have no window.</param>
/// <param name="IsConsole">Its file is certainly made for a console, and not for windows.</param>
internal sealed record ProgramFacts(string File, string Script = "", string Folder = "", string WhyNot = "", bool IsTyped = false, bool IsHeadless = false, bool IsConsole = false);

/// <summary>A program that is held on to, so that its number can't become that of another one.</summary>
internal interface IHeldProgram : IDisposable
{
    /// The polite way. False when there is none, as it has no window at all.
    bool AskToEnd();
    bool HasEnded(TimeSpan wait);
    void End();
}

/// <summary>The programs of this PC, so that tests can make some up.</summary>
internal interface IProgramTable
{
    IReadOnlyList<ProgramNow> All();
    /// Null when it has ended.
    ProgramFacts? About(ProgramId program);
    /// The file it was started from, and "" when Windows doesn't say. Null when it has ended, or when OmniGraft started it to read something.
    string? FileOf(ProgramId program) => About(program)?.File;
    /// What it was started with, or null when Windows doesn't say.
    string[]? WordsOf(ProgramId program) => CommandLine.Of(program.Number);
    /// The app whose command it certainly is. Claude Code isn't told here, as it has a file for each session.
    Provider? AgentOf(ProgramNow program);
    /// Whether it is the command of Kimi or Grok, also when only its name says so because Windows doesn't say its file.
    bool MayBeAgent(ProgramNow program);
    /// Null when it certainly is none that a person has at work.
    AgentCommand? CommandOf(ProgramNow program);
    IReadOnlySet<int> WithWindow();
    /// True only when it certainly has no console that a window or a terminal shows. Null when that couldn't be asked.
    bool? IsUnseen(ProgramId program);
    /// Null when Windows doesn't say.
    ProgramNet? Net();
    /// Also those whose windows nobody can see, as an icon beside the clock has.
    IReadOnlySet<int> OwnersOfWindows();
    /// Windows can end all in a job at once. False only when it certainly is in none, or ended.
    bool MayBeInJob(ProgramId program);
    /// Windows itself (http.sys) can hold the port for a program. False only when it certainly doesn't.
    bool MayListenThroughWindows(ProgramId program);
    /// Who is at the other end of its pipes, 0 for one that can't be told. Null when that couldn't be asked.
    IReadOnlyList<int>? PipeEnds(ProgramId program);
    /// Those that have a file open. Null when Windows doesn't say.
    IReadOnlyList<int>? HoldersOf(string file);
    /// Null when it has ended or can't be held.
    IHeldProgram? Hold(ProgramId program);
}

/// <summary>Knows which programs agents started. A program doesn't say who started the one that started it, once that one has ended. So what belongs to a
/// session is noted while it runs, at the looks at the sessions that are taken anyway. A link counts only when both ends were there at the same look, with the
/// time each began. Whatever was missed isn't listed, or as unsure, and only what passes every check of WhyNot can be stopped. That is no proof that nobody uses it.</summary>
/// <param name="file">Where the notes are kept over a restart, or null.</param>
public sealed partial class LeftWatch
{
    public const string FileName = "programs.json";
    private const int Version = 3;
    /// For so long after a program ended, one with its number for a parent is probably, but not certainly, its own.
    internal static readonly TimeSpan Probably = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SavesAgain = TimeSpan.FromSeconds(30), ToEnd = TimeSpan.FromSeconds(3);

    /// <summary>A command of an agent that was seen running, and the session it had then.</summary>
    internal sealed record Mark(ProgramId Program, Provider App, string Session = "", string Home = "", string Folder = "") { public string Title { get; init; } = ""; }

    /// <summary>All that the command of an agent had while it ran. One can go on to another conversation, and what it started stays.</summary>
    private sealed class Past { public HashSet<string> Sessions { get; } = new(StringComparer.OrdinalIgnoreCase); public HashSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase); }

    private sealed class Noted(ProgramNow program, Mark? itself, IReadOnlyList<Mark> above)
    {
        public ProgramId Id => program.Id;
        public string Name => program.Name;
        /// Set when it is the command of an agent.
        public Mark? Itself { get; set; } = itself;
        /// The agents it is below, the nearest first.
        public IReadOnlyList<Mark> Above => above;
        public bool IsUnsure { get; init; }
        /// Those between it and the nearest agent, its own starter first. They stay known after their end.
        public IReadOnlyList<ProgramId> Line { get; init; } = [];
        /// All of the line and the agent still ran when this was first seen, so also when it began. What a program starts without them can be for somebody else.
        public bool BeganAtWork { get; init; }
        /// It had a window, or was started from a program that had one, so a person can have worked there.
        public bool WasOpened { get; set; }
        public DateTimeOffset Seen { get; set; }
        public int Looks { get; set; }
        /// What it hands on to those it starts.
        public IReadOnlyList<Mark> Marks => Itself is { } its ? [its, .. above] : above;
    }

    private readonly IProgramTable table;
    private readonly Func<DateTimeOffset> now;
    private readonly string? file;
    private readonly bool saves;
    private readonly Lock gate = new();
    private readonly Dictionary<ProgramId, Noted> notes = [];
    /// Browsers that were only opened, so that each is asked once.
    private readonly HashSet<ProgramId> opened = [];
    private readonly Dictionary<ProgramId, Past> pasts = [];
    private IReadOnlyList<Agent> sessions = [];
    private string saved = "";
    private DateTimeOffset savedAt;

    public LeftWatch(string root, bool saves) : this(new ProgramTable(), () => DateTimeOffset.UtcNow, Path.Combine(root, FileName), saves) { }
    internal LeftWatch(IProgramTable table, Func<DateTimeOffset> now, string? file = null, bool saves = true)
    {
        (this.table, this.now, this.file, this.saves) = (table, now, file, saves);
        Load();
    }

    // Names, always without ".exe".

    private static readonly HashSet<string> Agents = Names("claude", "codex", "agy", "agent-host");
    /// Others have programs called kimi, grok or agent, so of those the file decides.
    private bool IsAgent(ProgramNow program) => Agents.Contains(program.Name) || table.MayBeAgent(program);
    private static readonly HashSet<string> Browsers = Names("chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium", "arc", "iexplore", "zen", "librewolf", "waterfox", "thorium", "msedgewebview2");
    /// Editors and other apps that an agent can open for the person, and what belongs to Windows' desktop.
    private static readonly HashSet<string> Apps = Names("code", "code - insiders", "codium", "vscodium", "cursor", "windsurf", "zed", "devenv", "antigravity", "chatgpt", "kiro", "trae", "notepad", "notepad++", "sublime_text",
        "idea64", "pycharm64", "webstorm64", "rider64", "clion64", "goland64", "phpstorm64", "rubymine64", "datagrip64", "rustrover64", "studio64", "fleet", "eclipse", "atom", "gvim", "emacs",
        "explorer", "windowsterminal", "wt", "openconsole", "applicationframehost", "docker desktop", "com.docker.backend", "winword", "excel", "powerpnt", "outlook");
    /// Those of Windows itself that people and agents run work with. All else in its folder is left alone.
    private static readonly HashSet<string> Tools = Names("cmd", "powershell", "cscript", "wscript", "ping", "curl", "timeout", "tar", "ssh", "robocopy", "findstr", "where", "more", "sort");
    /// Comes with each program in a console, and ends with it.
    private static bool IsOfConsole(string name) => name.Equals("conhost", StringComparison.OrdinalIgnoreCase);
    private static bool IsOurs(ProgramNow program) => program.Id.Number == Environment.ProcessId || program.Name.StartsWith("omnigraft", StringComparison.OrdinalIgnoreCase);
    private static HashSet<string> Names(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    /// Looks who is below whom now. Takes a few thousandths of a second.
    public void Note(IReadOnlyList<Agent> agents)
    {
        lock (gate)
        {
            var (all, at) = (table.All(), now());
            sessions = agents;
            var running = all.ToDictionary(p => p.Id.Number);
            var windows = table.WithWindow();
            var ends = false;
            // Whoever started another one is older.
            foreach (var program in all.OrderBy(p => p.Id.Started))
            {
                if (IsOfConsole(program.Name)) continue;
                if (!notes.TryGetValue(program.Id, out var its))
                {
                    if (New(program, agents, running, at) is not { } found) continue;
                    notes[program.Id] = its = found;
                }
                else if (MarkOf(program, agents, its.Itself) is { } mark) its.Itself = mark;
                if (its.Itself is { } now) ends |= Remember(now);
                (its.Seen, its.Looks) = (at, its.Looks + 1);
                its.WasOpened |= windows.Contains(program.Id.Number);
            }
            foreach (var gone in notes.Values.Where(n => !IsRunning(n.Id, running)).ToList())
            {
                ends |= gone.Itself is not null && gone.Seen >= savedAt;
                if (at - gone.Seen > Probably) notes.Remove(gone.Id);
            }
            opened.RemoveWhere(p => !IsRunning(p, running));
            var known = notes.Values.SelectMany(n => n.Marks).Select(m => m.Program).ToHashSet();
            foreach (var gone in pasts.Keys.Where(p => !known.Contains(p)).ToList()) pasts.Remove(gone);
            Save(at, running, ends);
        }
    }

    private Past PastOf(ProgramId agent) => pasts.TryGetValue(agent, out var its) ? its : pasts[agent] = new();
    /// True when it went on to another conversation, which must not be lost with a restart.
    private bool Remember(Mark mark)
    {
        var past = PastOf(mark.Program);
        if (mark.Folder.Length > 0) past.Folders.Add(mark.Folder);
        return mark.Session.Length > 0 && past.Sessions.Add(mark.Session) && past.Sessions.Count > 1;
    }

    private static bool IsRunning(ProgramId program, Dictionary<int, ProgramNow> running) => running.TryGetValue(program.Number, out var its) && its.Id == program;

    private Noted? New(ProgramNow program, IReadOnlyList<Agent> agents, Dictionary<int, ProgramNow> running, DateTimeOffset at)
    {
        var mark = MarkOf(program, agents, null);
        // Such as a server of Claude Code that all its sessions share. What is below it can belong to any of them.
        if (mark is null && IsAgent(program)) return null;
        var (above, isSure) = (Parent(program, running), true);
        if (above is null && ParentOf(program, running) is null)
        {
            // The number can have been given to another one in between, so this is no proof.
            above = notes.Values.Where(n => n.Id.Number == program.Parent && !IsRunning(n.Id, running) && n.Id.Started <= program.Id.Started && at - n.Seen <= Probably).MaxBy(n => n.Id.Started);
            isSure = false;
        }
        if (mark is not null) return new(program, mark, above?.Marks ?? []) { IsUnsure = above is not null && !isSure };
        if (above is null || IsOurs(program) || Apps.Contains(program.Name) || opened.Contains(program.Id)) return null;
        // The parts of a browser come with it.
        if (Browsers.Contains(program.Name) && !(above.Itself is null && above.Name.Equals(program.Name, StringComparison.OrdinalIgnoreCase)) && table.About(program.Id) is not { IsHeadless: true })
        {
            opened.Add(program.Id);
            return null;
        }
        IReadOnlyList<ProgramId> line = above.Itself is null ? [above.Id, .. above.Line] : [];
        return new(program, null, above.Marks) { Line = line, BeganAtWork = isSure && line.Append(above.Marks[0].Program).All(p => IsRunning(p, running)), IsUnsure = !isSure || above.Itself is null && above.IsUnsure, WasOpened = above.Itself is null && above.WasOpened };
    }

    /// The one that started it, when that runs now and is known.
    private Noted? Parent(ProgramNow program, Dictionary<int, ProgramNow> running) =>
        ParentOf(program, running) is { } its ? notes.GetValueOrDefault(its.Id) : null;
    private static ProgramNow? ParentOf(ProgramNow program, Dictionary<int, ProgramNow> running) =>
        running.TryGetValue(program.Parent, out var its) && its.Id.Started <= program.Id.Started && its.Id != program.Id ? its : null;

    private Mark? MarkOf(ProgramNow program, IReadOnlyList<Agent> agents, Mark? before)
    {
        if (agents.FirstOrDefault(a => a.Process == program.Id.Number && a.Started == program.Id.Started) is { } its) return Of(its);
        // It was that of a session, whose file can be gone a moment before it.
        if (before is not null && !IsAgent(program)) return before;
        if ((before?.App ?? table.AgentOf(program)) is not { } app) return null;
        // One in a terminal runs its sessions itself. After /new there can be several.
        var sessions = agents.Where(a => a.Home.Provider == app && a.Terminal == program.Id.Number && a.Server == 0).ToList();
        if (sessions is [var only]) return Of(only);
        if (before is not null && sessions.Count == 0) return before;
        var folder = sessions.Select(s => s.Folder).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is [var same] ? same : before?.Folder ?? table.About(program.Id)?.Folder ?? "";
        return new(program.Id, app, Folder: folder, Home: sessions.Count > 0 ? TokenRecords.Home(sessions[0].Home) : before?.Home ?? table.CommandOf(program)?.Home ?? "");

        Mark Of(Agent agent) => new(program.Id, agent.Home.Provider, agent.Id, TokenRecords.Home(agent.Home), agent.Folder) { Title = agent.Chat?.Title ?? "" };
    }

    /// What still runs of sessions that have ended, the newest first.
    public IReadOnlyList<LeftProgram> Look(IReadOnlyList<Account> accounts) { lock (gate) return LookNow(accounts); }

    private List<LeftProgram> LookNow(IReadOnlyList<Account> accounts)
    {
        var over = notes.Values.Where(n => n.Itself is null).ToList();
        if (over.Count == 0) return [];
        var all = table.All();
        var running = all.ToDictionary(p => p.Id.Number);
        over.RemoveAll(n => !IsRunning(n.Id, running) || n.Above.Any(a => IsRunning(a.Program, running)) || IsBelowAgent(running[n.Id.Number], running));
        if (over.Count == 0) return [];
        var ids = over.Select(n => n.Id).ToHashSet();
        var (windows, below, around) = (table.WithWindow(), Below(all, running), new Around(table, all, sessions));
        var found = new List<LeftProgram>();
        foreach (var its in over.Where(n => ParentOf(running[n.Id.Number], running) is not { } parent || !ids.Contains(parent.Id)).OrderByDescending(n => n.Id.Started))
        {
            var program = running[its.Id.Number];
            if (table.About(program.Id) is not { } about) continue;
            var tree = Gather([program], below, windows);
            var from = its.Above[0];
            var parts = tree.Parts.Count > 0 ? tree.Parts : [program];
            var whyNot = WhyNot(its, tree, around);
            found.Add(new(program.Id, from.App)
            {
                Parts = [.. parts.Select(p => new LeftPart(p.Id, p.Name, table.About(p.Id)?.Script ?? ""))],
                Folder = from.Folder.Length > 0 ? from.Folder : about.Folder, Session = from.Session, Title = from.Title,
                Home = accounts.FirstOrDefault(a => a.Provider == from.App && from.Home.Length > 0 && !Wsl.IsPath(a.HomeDir) && Files.Same(TokenRecords.Home(a), from.Home)),
                Memory = parts.Sum(p => p.Memory), Ports = [.. parts.SelectMany(p => around.Net?.Ports.GetValueOrDefault(p.Id.Number) ?? []).Distinct().Order()],
                WhyNot = whyNot, MayBeUsedBy = whyNot.Length == 0 ? around.OnlyOpen : [],
            });
        }
        return found;
    }

    private bool IsBelowAgent(ProgramNow program, Dictionary<int, ProgramNow> running)
    {
        for (var steps = 0; steps < 64 && ParentOf(program, running) is { } parent; steps++, program = parent)
            if (IsAgent(parent) || notes.GetValueOrDefault(parent.Id)?.Itself is not null) return true;
        return false;
    }

    private static ILookup<int, ProgramNow> Below(IReadOnlyList<ProgramNow> all, Dictionary<int, ProgramNow> running) =>
        all.Where(p => ParentOf(p, running) is not null).ToLookup(p => p.Parent);

    /// Parts go when it is stopped, with whoever started another one first. Why says what stands in the way of the whole.
    private sealed record Tree(List<ProgramNow> Parts) { public string Why { get; set; } = ""; }

    private Tree Gather(IReadOnlyList<ProgramNow> tops, ILookup<int, ProgramNow> below, IReadOnlySet<int> windows)
    {
        var (tree, next, seen) = (new Tree([]), new Queue<ProgramNow>(tops), new HashSet<ProgramId>());
        while (next.TryDequeue(out var program))
        {
            if (!seen.Add(program.Id) || IsOfConsole(program.Name)) continue;
            var isTop = tops.Contains(program);
            if (IsOurs(program)) { No(Phrase.Of("OmniGraft was started from it and would end too.")); continue; }
            if (IsAgent(program) || notes.GetValueOrDefault(program.Id)?.Itself is not null) { No(Phrase.Of("An agent runs below it and would end too.")); continue; }
            if (table.About(program.Id) is not { } about) continue;
            var isBrowser = Browsers.Contains(program.Name) && !about.IsHeadless && !tree.Parts.Any(p => p.Id.Number == program.Parent && p.Name.Equals(program.Name, StringComparison.OrdinalIgnoreCase));
            var why = isBrowser || Apps.Contains(program.Name) || windows.Contains(program.Id.Number) ? Phrase.Of("It has a window. Close it there.")
                : about.WhyNot.Length > 0 ? about.WhyNot : IsOfWindows(program, about) ? Phrase.Of("It is a part of Windows.") : "";
            if (why.Length > 0)
            {
                // Many starters keep a job, and Windows ends all in it together with them. So nothing can be promised to stay.
                No(isTop ? why : Phrase.Of("A program below it would have to stay, and could end with it."));
                continue;
            }
            if (about.IsTyped) No(Phrase.Of("Somebody may be typing in it. Close it in its own window."));
            tree.Parts.Add(program);
            foreach (var child in below[program.Id.Number]) next.Enqueue(child);
        }
        return tree;

        void No(string why) { if (tree.Why.Length == 0) tree.Why = why; }
    }

    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static bool IsOfWindows(ProgramNow program, ProgramFacts about) => !Tools.Contains(program.Name) && Files.IsInside(about.File, Windows);

    /// Ends one that Look has found, with what it started, after everything was looked at anew. Agents are the sessions as they are now.
    public LeftResult Stop(LeftProgram chosen, IReadOnlyList<Agent> agents)
    {
        lock (gate)
        {
            Note(agents);
            if (LookNow([]).FirstOrDefault(p => p.Id == chosen.Id) is not { } its)
                return table.All().Any(p => p.Id == chosen.Id) ? new(LeftEnd.Refused, Phrase.Of("It belongs to a session that is open now.")) : new(LeftEnd.Gone);
            if (its.WhyNot.Length > 0) return new(LeftEnd.Refused, its.WhyNot);
            // Only what the question named ends, and only with every open app named.
            if (its.Parts.Any(p => chosen.Parts.All(c => c.Id != p.Id)) || its.MayBeUsedBy.Except(chosen.MayBeUsedBy).Any()) return new(LeftEnd.Changed, Now: its);
            var held = new List<(LeftPart Part, IHeldProgram Program)>();
            try
            {
                var missed = Hold(its.Parts);
                var asked = held.Count(h => h.Program.AskToEnd());
                // Together they get this long.
                for (var waited = Stopwatch.StartNew(); asked > 0 && waited.Elapsed < ToEnd && held.Any(h => !h.Program.HasEnded(TimeSpan.FromMilliseconds(100)));) { }
                // Whoever starts others again goes first.
                foreach (var (_, program) in held) program.End();
                List<LeftPart> still = [.. missed, .. held.Where(h => !h.Program.HasEnded(TimeSpan.FromSeconds(2))).Select(h => h.Part)];
                // One that was started just then was in no question, so it is only named. What is held keeps its number, so those below are certainly its own.
                var numbers = held.ToDictionary(h => h.Part.Id.Number, h => h.Part.Id);
                still.AddRange(table.All().Where(p => !numbers.ContainsValue(p.Id) && !IsOfConsole(p.Name) && numbers.TryGetValue(p.Parent, out var parent) && parent.Started <= p.Id.Started).Select(p => new LeftPart(p.Id, p.Name, table.About(p.Id)?.Script ?? "")));
                return still.Count == 0 ? new(LeftEnd.Stopped) : new(LeftEnd.Partly, Still: still);
            }
            finally { foreach (var (_, program) in held) program.Dispose(); }

            // Hands back those that run and can't be held.
            List<LeftPart> Hold(IEnumerable<LeftPart> parts)
            {
                var missed = new List<LeftPart>();
                foreach (var part in parts)
                    if (table.Hold(part.Id) is { } program) held.Add((part, program));
                    else if (table.About(part.Id) is not null) missed.Add(part);
                return missed;
            }
        }
    }

    // The file. It has no title and nothing a program was started with.

    private sealed record SavedMark(int Number, long Started, Provider App, string Session, string Home, string Folder, List<string>? Sessions, List<string>? Folders);
    private sealed record SavedProgram(int Number, long Started, string Name, bool Unsure, bool Opened, bool AtWork, List<SavedLine>? Line, List<SavedMark> Agents);
    private sealed record SavedLine(int Number, long Started);
    private sealed record SavedAll(int V, long Seen, List<SavedProgram> Programs);

    private void Load()
    {
        if (file is null) return;
        try
        {
            if (!File.Exists(file) || JsonSerializer.Deserialize<SavedAll>(File.ReadAllText(file)) is not { V: Version, Programs: { } programs } all) return;
            foreach (var its in programs.Where(p => p is { Name: not null, Agents.Count: > 0 }))
            {
                var id = new ProgramId(its.Number, DateTimeOffset.FromFileTime(its.Started));
                notes[id] = new(new(id, 0, its.Name, 0), null, [.. its.Agents.Select(a => new Mark(new(a.Number, DateTimeOffset.FromFileTime(a.Started)), a.App, a.Session ?? "", a.Home ?? "", a.Folder ?? ""))])
                    { IsUnsure = its.Unsure, WasOpened = its.Opened, BeganAtWork = its.AtWork, Line = [.. (its.Line ?? []).OfType<SavedLine>().Select(l => new ProgramId(l.Number, DateTimeOffset.FromFileTime(l.Started)))], Seen = DateTimeOffset.FromFileTime(all.Seen), Looks = 2 };
                foreach (var a in its.Agents)
                {
                    var past = PastOf(new(a.Number, DateTimeOffset.FromFileTime(a.Started)));
                    past.Sessions.UnionWith((a.Sessions ?? []).OfType<string>());
                    past.Folders.UnionWith((a.Folders ?? []).OfType<string>());
                }
            }
        }
        // Without it, only what was noted before is forgotten.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { notes.Clear(); pasts.Clear(); }
    }

    /// While an agent works, much comes and goes within a moment. So it is written when something of a longer life changed, seldom, and at once when an agent ended.
    private void Save(DateTimeOffset at, Dictionary<int, ProgramNow> running, bool ends)
    {
        if (file is null || !saves || !ends && at - savedAt < SavesAgain) return;
        var programs = notes.Values.Where(n => n is { Itself: null, Looks: > 1 } && IsRunning(n.Id, running)).OrderBy(n => n.Id.Started).ThenBy(n => n.Id.Number)
            .Select(n => new SavedProgram(n.Id.Number, n.Id.Started.ToFileTime(), n.Name, n.IsUnsure, n.WasOpened, n.BeganAtWork, [.. n.Line.Select(l => new SavedLine(l.Number, l.Started.ToFileTime()))], [.. n.Above.Select(a => new SavedMark(a.Program.Number, a.Program.Started.ToFileTime(), a.App, a.Session, a.Home, a.Folder, [.. PastOf(a.Program).Sessions.Order(StringComparer.Ordinal)], [.. PastOf(a.Program).Folders.Order(StringComparer.Ordinal)]))])).ToList();
        var text = JsonSerializer.Serialize(programs);
        if (text == saved || programs.Count == 0 && saved.Length == 0 && !File.Exists(file)) return;
        try
        {
            if (!Directory.Exists(Path.GetDirectoryName(file))) return;
            Files.WriteAtomic(file, JsonSerializer.Serialize(new SavedAll(Version, at.ToFileTime(), programs)));
            (saved, savedAt) = (text, at);
        }
        // The next look tries again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
