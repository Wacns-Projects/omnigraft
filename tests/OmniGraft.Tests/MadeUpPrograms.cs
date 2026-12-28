using OmniGraft.Core;

namespace OmniGraft.Tests;

/// A PC of which only the tests know.
internal sealed class MadeUpPrograms : IProgramTable
{
    public static readonly DateTimeOffset Began = new(2030, 5, 14, 12, 0, 0, default);
    public List<ProgramNow> Running { get; } = [];
    public Dictionary<int, ProgramFacts> Facts { get; } = [];
    public HashSet<int> Windows { get; } = [];
    public Dictionary<int, IReadOnlyList<int>> Listening { get; } = [];
    public List<string> Done { get; } = [];
    public HashSet<int> Stuck { get; } = [];
    public Action<int> WhenEnded { get; set; } = _ => { };
    public Action WhenAsked { get; set; } = () => { };

    public ProgramId Start(int number, int parent, string name, int second = 0, ProgramFacts? facts = null)
    {
        var id = new ProgramId(number, Began.AddSeconds(second));
        Running.RemoveAll(p => p.Id.Number == number);
        Running.Add(new(id, parent, name, 10));
        Facts[number] = (facts ?? new($@"C:\tools\{name}.exe")) with { IsConsole = !Graphical.Contains(number) };
        return id;
    }
    public void End(params int[] numbers) => Running.RemoveAll(p => numbers.Contains(p.Id.Number));

    public IReadOnlyList<ProgramNow> All() => [.. Running];
    public ProgramFacts? About(ProgramId program) => Running.Any(p => p.Id == program) ? Facts[program.Number] : null;
    /// They only have the name of an agent.
    public HashSet<int> Others { get; } = [];
    private static Provider? Named(string name) => name switch { "codex" => Provider.ChatGpt, "agy" => Provider.Antigravity, "kimi" => Provider.Kimi, "agent" or "gork" => Provider.Grok, _ => name.StartsWith("grok", StringComparison.Ordinal) ? Provider.Grok : null };
    public Provider? AgentOf(ProgramNow program) => MayBeAgent(program) && Facts[program.Id.Number].File.Length > 0 ? Named(program.Name) : null;
    public bool MayBeAgent(ProgramNow program) => !Others.Contains(program.Id.Number) && Named(program.Name) is not null;
    public Dictionary<int, string[]> Words { get; } = [];
    public string[]? WordsOf(ProgramId program) => Words.GetValueOrDefault(program.Number);
    /// OmniGraft started them to read something.
    public HashSet<int> Readers { get; } = [];
    public string? FileOf(ProgramId program) => Readers.Contains(program.Number) ? null : About(program)?.File;
    public IReadOnlySet<int> WithWindow() => Windows;
    /// Those that a window or a tab shows, and those of which Windows says nothing.
    public HashSet<int> Seen { get; } = [];
    /// Made for windows, to be said before they start, and those that own a window nobody sees.
    public HashSet<int> Graphical { get; } = [];
    public HashSet<int> Icons { get; } = [];
    public IReadOnlySet<int> OwnersOfWindows() => Icons;
    /// Have a window once the agent has ended.
    public HashSet<int> OpenLater { get; } = [];
    public HashSet<int> InJob { get; } = [];
    public bool MayBeInJob(ProgramId program) => InJob.Contains(program.Number);
    public HashSet<int> ThroughWindows { get; } = [];
    public bool MayListenThroughWindows(ProgramId program) => ThroughWindows.Contains(program.Number);
    public Dictionary<int, IReadOnlyList<int>?> Pipes { get; } = [];
    public IReadOnlyList<int>? PipeEnds(ProgramId program) => Pipes.TryGetValue(program.Number, out var ends) ? ends : [];
    public Func<string, IReadOnlyList<int>?> HoldersOfFile { get; set; } = _ => [];
    public IReadOnlyList<int>? HoldersOf(string file) => HoldersOfFile(file);
    public HashSet<int> Silent { get; } = [];
    public bool? IsUnseen(ProgramId program) => Silent.Contains(program.Number) ? null : !Seen.Contains(program.Number);
    public Dictionary<int, string> Homes { get; } = [];
    public HashSet<int> Unclear { get; } = [];
    /// Apps that are open, or their servers, by the name a person knows.
    public Dictionary<int, (Provider App, string Name)> OpenApps { get; } = [];
    public AgentCommand? CommandOf(ProgramNow program) => OpenApps.TryGetValue(program.Id.Number, out var its) ? new(its.App, Homes.GetValueOrDefault(program.Id.Number) ?? "", Facts[program.Id.Number].Folder) { OpenApp = its.Name }
        : Unclear.Contains(program.Id.Number) ? new(null, "", Facts[program.Id.Number].Folder)
        : (program.Name == "claude" ? Provider.Claude : MayBeAgent(program) ? Named(program.Name) : null) is { } app ? new(app, Homes.GetValueOrDefault(program.Id.Number) ?? "", Facts[program.Id.Number].Folder) : null;
    public List<ProgramLink> Links { get; } = [];
    public bool SaysNoPorts { get; set; }
    public ProgramNet? Net() => SaysNoPorts ? null : new(Listening, Links);
    public IHeldProgram? Hold(ProgramId program) => Running.Any(p => p.Id == program) ? new Held(this, program.Number) : null;

    private sealed class Held(MadeUpPrograms table, int number) : IHeldProgram
    {
        public bool AskToEnd() { table.Done.Add($"ask {number}"); table.WhenAsked(); return false; }
        public bool HasEnded(TimeSpan wait) => table.Running.All(p => p.Id.Number != number);
        public void End()
        {
            table.Done.Add($"end {number}");
            if (table.Stuck.Contains(number)) return;
            table.End(number);
            table.WhenEnded(number);
        }
        public void Dispose() => table.Done.Add($"let go {number}");
    }
}
