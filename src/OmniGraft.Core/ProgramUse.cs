using System.Diagnostics;

namespace OmniGraft.Core;

/// <summary>What a program and all that it started need of this PC now.</summary>
/// <param name="Memory">In bytes, only what is theirs alone.</param>
/// <param name="Processor">Of all processors together, in percent. Null at the first look, as it takes two.</param>
public sealed record ProgramUse(long Memory, double? Processor, int Programs)
{
    /// How many sessions run in it, for a program that can have several. They can't be told apart then.
    public int Sessions { get; init; } = 1;

    public static ProgramUse operator +(ProgramUse one, ProgramUse other) => new(one.Memory + other.Memory, one.Processor + other.Processor, one.Programs + other.Programs) { Sessions = one.Sessions + other.Sessions };

    /// Those with a session of it, each program once.
    public static ProgramUse? Sum(IEnumerable<Agent> sessions) => sessions.Where(a => a.Use is not null).GroupBy(UseWatch.RootOf).Select(g => g.First().Use!).Aggregate((ProgramUse?)null, (sum, use) => sum is null ? use : sum + use);
}

/// <summary>Adds up what programs need, with what they started. Only Windows' own list of programs is read, and nothing is kept but the last two looks. Used by one thread at a time.</summary>
public sealed class UseWatch
{
    /// Shorter than this, a moment of work would look like much.
    internal static readonly TimeSpan Least = TimeSpan.FromSeconds(1);
    private readonly Func<IReadOnlyList<ProgramNow>> all;
    private readonly Func<TimeSpan> clock;
    private readonly int processors;
    private (TimeSpan At, Dictionary<ProgramId, long> Worked)? before, last;

    public UseWatch() : this(new ProgramTable().All, () => Stopwatch.GetElapsedTime(0), Environment.ProcessorCount) { }
    internal UseWatch(Func<IReadOnlyList<ProgramNow>> all, Func<TimeSpan> clock, int processors) => (this.all, this.clock, this.processors) = (all, clock, processors);

    /// The program that a session runs in, or 0 when that isn't known.
    public static int RootOf(Agent session) => session.Process > 0 ? session.Process : session.Server > 0 ? session.Server : session.Terminal;

    /// The sessions with what each needs.
    public IReadOnlyList<Agent> With(IReadOnlyList<Agent> sessions)
    {
        if (sessions.Count == 0) return sessions;
        var many = sessions.CountBy(RootOf).ToDictionary();
        var uses = Of(many.Keys);
        return [.. sessions.Select(s => uses.GetValueOrDefault(RootOf(s)) is { } use ? s with { Use = use with { Sessions = many[RootOf(s)] } } : s)];
    }

    /// By the number of each program that runs. One that another one of them started counts for itself alone.
    public IReadOnlyDictionary<int, ProgramUse> Of(IEnumerable<int> programs)
    {
        var (now, running) = (clock(), all());
        if (last is { } newest && now - newest.At >= Least) before = newest;
        if (last is null || now - last.Value.At >= Least) last = (now, running.ToDictionary(p => p.Id, p => p.Worked));

        var numbers = running.ToDictionary(p => p.Id.Number);
        var roots = programs.Where(numbers.ContainsKey).ToHashSet();
        var below = running.ToLookup(p => p.Parent);
        return roots.ToDictionary(r => r, r =>
        {
            var (its, open) = (new List<ProgramNow>(), new Stack<ProgramNow>([numbers[r]]));
            while (open.TryPop(out var program))
            {
                its.Add(program);
                // Windows gives the number of a program that ended to a new one, which is then younger than those it seems to have started.
                foreach (var child in below[program.Id.Number]) if (child.Id.Started >= program.Id.Started && child.Id != program.Id && !roots.Contains(child.Id.Number)) open.Push(child);
            }
            return new ProgramUse(its.Sum(p => p.Memory), before is { } then && now > then.At ? Share(its.Sum(p => Math.Max(0, p.Worked - then.Worked.GetValueOrDefault(p.Id))), now - then.At) : null, its.Count);
        });

        double Share(long worked, TimeSpan time) => Math.Min(100, 100.0 * worked / time.Ticks / processors);
    }
}
