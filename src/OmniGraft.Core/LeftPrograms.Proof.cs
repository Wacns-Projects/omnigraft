using System.Net;

namespace OmniGraft.Core;

/// <summary>A command or server of an agent's app that runs now. App is null when it can't be told, and Home and Folder are "" then.</summary>
internal sealed record AgentCommand(Provider? App, string Home, string Folder)
{
    /// Such as "ChatGPT" for an app that is merely open, or its server. "" for a command that somebody works with.
    public string OpenApp { get; init; } = "";
    /// Being open says nothing about where it works, or whether it does.
    public bool IsOnlyOpen => OpenApp.Length > 0 && Folder.Length == 0;
}

/// <summary>One end of a connection. IsOpen is false while it is being closed.</summary>
internal sealed record ProgramLink(int Owner, IPAddress Here, int Port, IPAddress There, int OtherPort, bool IsOpen = true);

/// <summary>Ports are those each number listens on.</summary>
internal sealed record ProgramNet(IReadOnlyDictionary<int, IReadOnlyList<int>> Ports, IReadOnlyList<ProgramLink> Links);

/// What is looked at before a program can be stopped. Whatever isn't known counts against it. It can't show that nobody uses a program, so the question says so too.
public sealed partial class LeftWatch
{
    /// <summary>What all the proofs of one look need, looked up only when something is left.</summary>
    private sealed class Around(IProgramTable table, IReadOnlyList<ProgramNow> all, IReadOnlyList<Agent> sessions)
    {
        private readonly Dictionary<string, string[]> places = new(StringComparer.OrdinalIgnoreCase);
        private bool isSilent;
        public IReadOnlyList<Agent> Sessions => sessions;
        public IReadOnlyList<ProgramNow> All => all;
        private IReadOnlyList<(ProgramNow Program, AgentCommand Command)> Pairs => field ??= [.. all.Select(p => (p, table.CommandOf(p)!)).Where(p => p.Item2 is not null)];
        public IEnumerable<AgentCommand> Commands => Pairs.Select(p => p.Command);
        /// Without those whose session says itself where it works.
        public IEnumerable<AgentCommand> Others => Pairs.Where(p => !sessions.Any(s => s.Folder.Length > 0 && s.Process == p.Program.Id.Number && s.Started == p.Program.Id.Started)).Select(p => p.Command);
        /// The names of the apps that are open without a word about where they work. A server that one of them started goes with it.
        public IReadOnlyList<string> OnlyOpen
        {
            get
            {
                if (field is not null) return field;
                var running = all.ToDictionary(p => p.Id.Number);
                var open = Pairs.Where(p => p.Command.IsOnlyOpen).ToDictionary(p => p.Program.Id, p => p.Command.OpenApp);
                return field = [.. open.Where(p => !IsBelowOne(running[p.Key.Number])).Select(p => p.Value).Distinct().Order(StringComparer.Ordinal)];

                bool IsBelowOne(ProgramNow program)
                {
                    for (var steps = 0; steps < 64 && ParentOf(program, running) is { } parent; steps++, program = parent) if (open.ContainsKey(parent.Id)) return true;
                    return false;
                }
            }
        }
        public IReadOnlySet<int> Owners => field ??= table.OwnersOfWindows();
        public ProgramNet? Net { get; } = table.Net();

        /// Once Windows says nothing of a console, the others aren't asked in this look, as each could take seconds.
        public bool IsUnseen(ProgramId program)
        {
            if (isSilent || table.IsUnseen(program) is not { } isUnseen) { isSilent = true; return false; }
            return isUnseen;
        }

        public bool AreSame(string a, string b) => Compare(a, b, (x, y) => x.Equals(y, StringComparison.OrdinalIgnoreCase));
        /// Work in a folder is also work in those inside it.
        public bool Overlap(string a, string b) => Compare(a, b, (x, y) => x.Equals(y, StringComparison.OrdinalIgnoreCase) || Files.IsInside(x, y) || Files.IsInside(y, x));

        /// True also when one of them isn't known. A link leads to the same folder under another name.
        private bool Compare(string a, string b, Func<string, string, bool> fits) => a.Length == 0 || b.Length == 0 || Names(a) is not { } first || Names(b) is not { } second || first.Any(x => second.Any(y => fits(x, y)));
        private string[]? Names(string folder)
        {
            if (places.TryGetValue(folder, out var known)) return known.Length > 0 ? known : null;
            try { return places[folder] = [.. new[] { Files.Full(folder), Files.Real(folder) }.Distinct(StringComparer.OrdinalIgnoreCase)]; }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { places[folder] = []; return null; }
        }
    }

    /// The first thing that speaks against it or isn't known, in words, or "".
    private string WhyNot(Noted its, Tree tree, Around around)
    {
        var parts = tree.Parts.Select(p => notes.GetValueOrDefault(p.Id)).ToList();
        if (its.IsUnsure || parts.Any(p => p is { IsUnsure: true })) return Phrase.Of("What started it had ended before OmniGraft saw it, so it isn’t certain that it comes from an agent.");
        if (its.WasOpened || parts.Any(p => p is { WasOpened: true })) return Phrase.Of("It has or had a window, so you may be using it. Close it there.");
        if (tree.Why.Length > 0) return tree.Why;
        if (tree.Parts.Count == 0 || parts.Any(p => p is not { BeganAtWork: true })) return Phrase.Of("Not all of it began while the agent and what it started in between still ran, so a part can be yours.");
        if (tree.Parts.Any(p => table.About(p.Id) is not { IsConsole: true })) return Phrase.Of("A part of it is made to have windows, so you may be using it.");
        if (tree.Parts.Any(p => around.Owners.Contains(p.Id.Number))) return Phrase.Of("A part of it has a window or an icon that may be in use.");
        if (WhyInJob(its, tree, around) is { Length: > 0 } job) return job;
        if (WhyInSession(its, around) is { Length: > 0 } again) return again;
        if (WhyInFolder(its, tree, around) is { Length: > 0 } near) return near;
        if (WhyConnected(tree, around.Net) is { Length: > 0 } used) return used;
        if (tree.Parts.Any(p => table.MayListenThroughWindows(p.Id))) return Phrase.Of("Windows may hold a port for it, and doesn’t say who is connected.");
        var own = tree.Parts.Select(p => p.Id.Number).ToHashSet();
        if (tree.Parts.Any(p => table.PipeEnds(p.Id) is not { } ends || !ends.All(own.Contains))) return Phrase.Of("Another program may be connected to it by a pipe.");
        return tree.Parts.All(p => around.IsUnseen(p.Id)) ? "" : Phrase.Of("It may be shown in a window or in a tab of a terminal. Close it there.");
    }

    /// Those further below whose own starter has ended are no parts, but could end with it.
    private string WhyInJob(Noted its, Tree tree, Around around)
    {
        var parts = tree.Parts.Select(p => p.Id).ToHashSet();
        var running = around.All.ToDictionary(p => p.Id.Number);
        foreach (var other in around.All)
        {
            if (other.Id.Started < its.Id.Started || parts.Contains(other.Id) || IsOfConsole(other.Name) || ParentOf(other, running) is not null) continue;
            if (notes.TryGetValue(other.Id, out var known) && known.Itself is null ? known.Line.Any(parts.Contains) : table.MayBeInJob(other.Id)) return Phrase.Of("A program whose starter has ended may be a part of it, and could end with it.");
        }
        return "";
    }

    private string WhyInSession(Noted its, Around around)
    {
        foreach (var mark in its.Above)
        {
            var past = PastOf(mark.Program);
            if (sessions.Any(s => past.Sessions.Contains(s.Id) && IsOpen(s))) return Phrase.Of("Its conversation is open again and may use it.");
            // Each open session of Claude Code has a file that names it. The list of Codex leaves out those that have been quiet for long, and the others have none.
            if (mark.App == Provider.Claude && past.Sessions.Count > 0) continue;
            if (around.Commands.Any(c => (c.App ?? mark.App) == mark.App && (around.AreSame(c.Home, mark.Home) || past.Folders.Count == 0 || !c.IsOnlyOpen && IsNear(c.Folder)))
                || around.Sessions.Any(s => s.Home.Provider == mark.App && (around.AreSame(TokenRecords.Home(s.Home), mark.Home) || IsNear(s.Folder))))
                return Phrase.Of($"{(mark.App == Provider.ChatGpt ? "Codex" : Providers.Label(mark.App))} still runs, and one of its conversations may use it.");

            bool IsNear(string folder) => past.Folders.Count == 0 || past.Folders.Any(f => around.Overlap(f, folder));
        }
        return "";
    }

    /// Codex's list also has those that finished a short time ago, and their terminal can be closed.
    private bool IsOpen(Agent its) => its.Home.Provider != Provider.ChatGpt || CodexLock.IsOpen(TokenRecords.Home(its.Home), its.Id, its.Written, null, now(), table.HoldersOf) != false;

    /// One that is only open is no reason here. The question names it.
    private string WhyInFolder(Noted its, Tree tree, Around around)
    {
        var folders = its.Above.SelectMany(m => PastOf(m.Program).Folders).Concat(tree.Parts.Select(p => table.About(p.Id)?.Folder ?? "")).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool IsNear(string folder) => folders.Count == 0 || folders.Any(f => around.Overlap(f, folder));
        return around.Sessions.Any(s => IsNear(s.Folder)) || around.Others.Any(c => (folders.Count == 0 || !c.IsOnlyOpen) && IsNear(c.Folder)) ? Phrase.Of("An agent works in the same folder, or it isn’t known where, and may use it.") : "";
    }

    /// From here on Windows gives ports to those who ask, and no system does so below the other one.
    private const int FirstOfClients = 49152, LowestOfClients = 32768;

    private static string WhyConnected(Tree tree, ProgramNet? net)
    {
        if (net is null) return Phrase.Of("Windows doesn’t say who is connected to it.");
        var (own, links) = (tree.Parts.Select(p => p.Id.Number).ToHashSet(), net.Links);
        var ports = own.SelectMany(n => net.Ports.GetValueOrDefault(n) ?? []).ToHashSet();
        return links.FirstOrDefault(IsUse) is { } link ? Phrase.Of($"Something is connected to its port {(own.Contains(link.Owner) ? link.Port : link.OtherPort)}.") : "";

        bool IsUse(ProgramLink its)
        {
            if (!own.Contains(its.Owner)) return ports.Contains(its.OtherPort) && IsHere(its);
            if (!ports.Contains(its.Port) && IsAsked(its)) return false;
            var other = links.FirstOrDefault(l => l.Port == its.OtherPort && l.OtherPort == its.Port && l.Here.Equals(its.There) && l.There.Equals(its.Here));
            // Without another end here it is another device, or a program that is gone when it is being closed.
            return other is null ? its.IsOpen || !IsHere(its) : !own.Contains(other.Owner);
        }
        // It asked somebody else, and isn't asked itself. A server that takes no new clients still serves those it has, but no longer shows its port as such, so this has to be sure.
        bool IsAsked(ProgramLink its) => IsHere(its) ? net.Ports.Values.Any(p => p.Contains(its.OtherPort)) : its.Port >= FirstOfClients && its.OtherPort < LowestOfClients;
        static bool IsHere(ProgramLink its) => IPAddress.IsLoopback(its.There) || its.There.Equals(its.Here);
    }
}
