using System.Collections.Concurrent;
using System.Net;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Every combination of what can be found out about a program that was left running. It can be stopped only when each condition is met for certain, so a later
/// change that opens a gap for one of them fails here.</summary>
public sealed class LeftProofTests
{
    private const string Work = @"C:\work\shop", Elsewhere = @"D:\other";
    private static readonly DateTimeOffset Noon = MadeUpPrograms.Began;

    /// <summary>One way a condition can be. Reason is "" for the good ones. Doubt is an app that the question has to name.</summary>
    private sealed record Way(string Name, string Reason, Action<World> Make, string Doubt = "");

    private sealed class World
    {
        public MadeUpPrograms Table { get; } = new();
        public string Agent { get; set; } = "claude";
        public bool IsGuessed { get; set; }
        public bool HasLateChild { get; set; }
        public bool HasChildWithoutLine { get; set; }
        public ProgramFacts Server { get; set; } = new(@"C:\tools\node.exe", "vite.js", Work + @"\web");
        /// While the agent still works.
        public Action Meanwhile { get; set; } = () => { };
        /// The sessions after it ended, and those before for an agent that is no Claude Code.
        public List<Agent> Now { get; } = [];
        public List<Agent> Before { get; } = [];
        private int number = 100;

        public Agent Session(string id, string folder, int process) => new(Account.Default(Provider.Claude), id, AgentState.Idle, null) { Process = process, Started = Noon, Folder = folder };
        public void Runs(string name, string home, string folder, bool isUnclear = false)
        {
            Table.Start(++number, 1, name, 5, new($@"C:\tools\{name}.exe", Folder: folder));
            Table.Homes[number] = home;
            if (isUnclear) Table.Unclear.Add(number);
        }
        public void Opens(string name, Provider app, string home, string folder)
        {
            Runs(name, home, folder);
            Table.OpenApps[number] = (app, name);
        }
        public void Deaf() => Meanwhile += () => Table.Listening.Remove(13);
        public void Connect(int from, int to, string address = "127.0.0.1", bool isOpen = true, bool hasOther = true)
        {
            var (here, there) = (IPAddress.Loopback, IPAddress.Parse(address));
            Table.Links.Add(new(to, here, 5173, there, 60_000, isOpen));
            if (hasOther) Table.Links.Add(new(from, there, 60_000, here, 5173, isOpen));
        }

        /// The agent (10) runs a shell (11) with a server (12), which has a helper (13) that listens. Then the agent and the shell end.
        public LeftWatch Make()
        {
            var watch = new LeftWatch(Table, () => Noon.AddSeconds(20));
            Table.Start(10, 1, Agent, 0, new($@"C:\tools\{Agent}.exe", Folder: Work));
            Table.Homes[10] = @"C:\home";
            Table.Start(11, 10, "bash", 1);
            if (!IsGuessed) Start();
            List<Agent> at = Agent == "claude" ? [Session("one", Work, 10)] : [.. Before];
            watch.Note(at);
            Meanwhile();
            if (HasChildWithoutLine) { Table.End(11); Table.Start(13, 12, "esbuild", 10); }
            if (Agent == "claude") watch.Note([Session("two", Work, 10)]); else watch.Note(at);
            Table.End(10, 11);
            Table.Windows.Clear();
            Table.Windows.UnionWith(Table.OpenLater);
            if (IsGuessed) Start();
            if (HasLateChild) Table.Start(13, 12, "esbuild", 15);
            watch.Note(Now);
            return watch;

            void Start()
            {
                Table.Start(12, 11, "node", 2, Server);
                if (!HasLateChild && !HasChildWithoutLine) Table.Start(13, 12, "esbuild", 3);
                Table.Listening[13] = [5173];
            }
        }
    }

    private static readonly Way[][] Conditions =
    [
        [new("seen being started", "", _ => { }), new("its parent had ended", "isn’t certain", w => w.IsGuessed = true)],
        [new("all began at work", "", _ => { }), new("a part began later", "a part can be yours", w => w.HasLateChild = true),
            // The shell between the agent and the server had ended, as when a person starts something through a daemon while the session is open.
            new("a part began without the line", "a part can be yours", w => w.HasChildWithoutLine = true)],
        [
            new("a part is made for windows", "made to have windows", w => w.Table.Graphical.Add(13)), new("it is made for windows", "made to have windows", w => w.Table.Graphical.Add(12)), new("an icon", "window or an icon", w => w.Table.Icons.Add(13)),
            new("something below has a window", "could end with it", w => w.Meanwhile = () => { w.Table.Start(14, 13, "tool", 4); w.Table.OpenLater.Add(14); }),
            new("an orphan", "could end with it", w => { w.Table.Start(15, 77, "tool", 9); w.Table.InJob.Add(15); }), new("an orphan without a job", "", w => w.Table.Start(15, 77, "tool", 9)),
            new("free", "", _ => { }), new("had a window", "had a window", w => w.Meanwhile = () => w.Table.Windows.Add(12)), new("a part had one", "had a window", w => w.Meanwhile = () => w.Table.Windows.Add(13)),
            new("somebody types", "typing", w => w.Server = w.Server with { IsTyped = true }), new("another person's", "administrator", w => w.Server = w.Server with { WhyNot = "It runs as administrator or for somebody else." }),
        ],
        [
            new("closed", "", _ => { }), new("open again", "open again", w => w.Now.Add(w.Session("two", Elsewhere, 90))), new("an earlier one is open", "open again", w => w.Now.Add(w.Session("ONE", Elsewhere, 90))),
            new("no other command", "", w => w.Agent = "agy"), new("one of another account and folder", "", w => { w.Agent = "agy"; w.Runs("agy", @"C:\home2", Elsewhere); }),
            new("one of another app", "", w => { w.Agent = "agy"; w.Runs("grok", @"C:\home", Elsewhere); }),
            new("one of the account", "still runs", w => { w.Agent = "agy"; w.Runs("agy", @"C:\HOME\", Elsewhere); }), new("one in the folder", "still runs", w => { w.Agent = "agy"; w.Runs("agy", @"C:\home2", Work); }),
            new("one of who knows whom", "still runs", w => { w.Agent = "agy"; w.Runs("agy", "", Elsewhere); }), new("perhaps one", "still runs", w => { w.Agent = "agy"; w.Runs("node", "", Elsewhere, isUnclear: true); }),
            new("its app is open with the account", "still runs", w => { w.Agent = "agy"; w.Opens("Antigravity", Provider.Antigravity, @"C:\home", ""); }),
            new("its app is open with who knows whom", "still runs", w => { w.Agent = "agy"; w.Opens("Antigravity", Provider.Antigravity, "", ""); }),
            new("its app is open with another account", "", w => { w.Agent = "agy"; w.Opens("Antigravity", Provider.Antigravity, @"C:\home2", ""); }, "Antigravity"),
            // Its list leaves out sessions that have been quiet for long, so an ID that isn't in it proves nothing.
            new("known, but Codex runs", "Codex still runs", w => { w.Agent = "codex"; w.Before.Add(new(Account.Default(Provider.ChatGpt), "one", AgentState.Idle, null) { Terminal = 10, Folder = Work }); w.Runs("codex", "", Elsewhere); }),
        ],
        [
            new("nobody near", "", _ => { }), new("a session elsewhere", "", w => w.Now.Add(w.Session("x", Elsewhere, 91))), new("a session there", "same folder", w => w.Now.Add(w.Session("x", @"c:\WORK\shop\", 91))),
            new("a session inside", "same folder", w => w.Now.Add(w.Session("x", Work + @"\web\src", 91))), new("a session above", "same folder", w => w.Now.Add(w.Session("x", @"C:\work", 91))),
            new("a session who knows where", "same folder", w => w.Now.Add(w.Session("x", "", 91))), new("a command there", "same folder", w => w.Runs("kimi", @"C:\k", Work)), new("a command who knows where", "same folder", w => w.Runs("kimi", @"C:\k", "")),
            new("an app is open", "", w => w.Opens("ChatGPT", Provider.ChatGpt, @"C:\c", ""), "ChatGPT"), new("an app works there", "same folder", w => w.Opens("ChatGPT", Provider.ChatGpt, @"C:\c", Work + @"\web")),
        ],
        [
            new("nobody connected", "", _ => { }), new("only its own part", "", w => w.Connect(12, 13)), new("its own pipes", "", w => { w.Table.Pipes[12] = [13]; w.Table.Pipes[13] = [12]; }), new("a client at a pipe", "by a pipe", w => w.Table.Pipes[13] = [12, 500]), new("a pipe nobody can read", "by a pipe", w => w.Table.Pipes[13] = null),
            new("a pipe of who knows whom", "by a pipe", w => w.Table.Pipes[12] = [0]), new("a port of Windows", "hold a port", w => w.Table.ThroughWindows.Add(13)), new("one that is gone", "", w => w.Connect(0, 13, isOpen: false, hasOther: false)),
            new("another program", "port 5173", w => w.Connect(500, 13)), new("another device", "port 5173", w => w.Connect(0, 13, "192.168.0.7", hasOther: false)),
            // Such as when another program holds the server's end.
            new("only the other end is told", "port 5173", w => w.Table.Links.Add(new(500, IPAddress.IPv6Loopback, 60_000, IPAddress.IPv6Loopback, 5173))), new("Windows is silent", "doesn’t say who", w => w.Table.SaysNoPorts = true),
            // A server that takes no new clients still serves those it has.
            new("still serves another program", "port 5173", w => { w.Deaf(); w.Connect(500, 13); }), new("still serves another device", "port 5173", w => { w.Deaf(); w.Connect(0, 13, "192.168.0.7", hasOther: false); }),
            new("still serves at any port", "port 50000", w => { w.Deaf(); w.Table.Links.AddRange([new(13, IPAddress.Loopback, 50_000, IPAddress.Loopback, 60_000), new(500, IPAddress.Loopback, 60_000, IPAddress.Loopback, 50_000)]); }),
            new("still serves only itself", "", w => { w.Deaf(); w.Connect(12, 13); }), new("served one that is gone", "", w => { w.Deaf(); w.Connect(0, 13, isOpen: false, hasOther: false); }),
            // What it asks of others is no use of it.
            new("asks a database here", "", w => { w.Table.Listening[500] = [5432]; w.Table.Links.AddRange([new(13, IPAddress.Loopback, 60_001, IPAddress.Loopback, 5432), new(500, IPAddress.Loopback, 5432, IPAddress.Loopback, 60_001)]); }),
            new("asks a page elsewhere", "", w => w.Table.Links.Add(new(12, IPAddress.Parse("192.168.0.2"), 60_002, IPAddress.Parse("203.0.113.5"), 443))),
        ],
        [new("not shown", "", _ => { }), new("shown", "tab of a terminal", w => w.Table.Seen.Add(12)), new("a part is shown", "tab of a terminal", w => w.Table.Seen.Add(13)), new("nobody can tell", "tab of a terminal", w => w.Table.Silent.Add(13))],
    ];

    private static IEnumerable<Way[]> All() => Conditions.Aggregate((IEnumerable<Way[]>)[[]], (all, next) => all.SelectMany(a => next.Select(n => (Way[])[.. a, n])));

    [Fact]
    public void Only_with_every_condition_met_can_it_be_stopped()
    {
        var (wrong, stopped, count) = (new ConcurrentBag<string>(), 0, 0);
        Parallel.ForEach(All(), ways =>
        {
            Interlocked.Increment(ref count);
            var world = new World();
            foreach (var way in ways) way.Make(world);
            var bad = ways.Where(w => w.Reason.Length > 0).ToList();
            var doubts = ways.Where(w => w.Doubt.Length > 0).Select(w => w.Doubt).Order(StringComparer.Ordinal).ToList();
            var watch = world.Make();
            var left = watch.Look([]).SingleOrDefault(p => p.Id.Number == 12);
            string Problem()
            {
                if (left is null) return "not listed";
                if (bad.Count == 0 != (left.WhyNot.Length == 0)) return $"can be stopped: {left.WhyNot.Length == 0} {left.WhyNot}";
                if (bad.Count == 1 && !left.WhyNot.Contains(bad[0].Reason)) return $"wrong reason: {left.WhyNot}";
                if (!left.MayBeUsedBy.SequenceEqual(bad.Count == 0 ? doubts : [])) return $"may be used by: {string.Join(", ", left.MayBeUsedBy)}";
                // An app that no question named has to be asked about.
                if (bad.Count == 0 && doubts.Count > 0 && (watch.Stop(left with { MayBeUsedBy = [] }, world.Now) is not { End: LeftEnd.Changed, Now.MayBeUsedBy: var named } || !named.SequenceEqual(doubts) || world.Table.Done.Count > 0)) return "stopped without a word about the app";
                // The look right before stopping has the last word, whatever stood in the list.
                var said = watch.Stop(left with { WhyNot = "" }, world.Now);
                var ended = world.Table.Done.Where(d => d.StartsWith("end")).ToList();
                if (bad.Count > 0) return said.End == LeftEnd.Refused && ended.Count == 0 ? "" : $"stopped: {said.End}";
                Interlocked.Increment(ref stopped);
                return said.End == LeftEnd.Stopped && ended.SequenceEqual(["end 12", "end 13"]) ? "" : $"not stopped: {said.End} {said.Why}";
            }
            if (Problem() is { Length: > 0 } problem) wrong.Add($"{string.Join(", ", ways.Where(b => b.Reason.Length + b.Doubt.Length > 0).Select(b => b.Name))}: {problem}");
        });
        // Those with the fewest faults say best which guard is missing.
        Assert.True(wrong.IsEmpty, $"Expected none, but {wrong.Count} of {count} are wrong, such as {string.Join(" | ", wrong.OrderBy(w => w.Count(c => c == ',')).Distinct().Take(12))}");
        Assert.Equal(Conditions.Aggregate(1, (all, next) => all * next.Count(w => w.Reason.Length == 0)), stopped);
    }
}
