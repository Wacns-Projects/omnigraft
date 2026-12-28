using System.Text.Json.Nodes;

namespace OmniGraft.App;

/// <summary>One choice, and when and where it was made.</summary>
/// <param name="At">Milliseconds since 1970 by the clock of that PC, but always more than whatever that PC knew for this choice. So a change made after seeing another counts as the later one, however the clocks are set.
/// 0 for one that stays on this PC: nobody chose it, or another has a value that only a newer version can read.</param>
/// <param name="By">The made-up id of that PC.</param>
internal sealed record SyncEntry(JsonNode Value, long At, string By)
{
    /// The changes that this one was made after, each with its time by the id of its PC. Whoever isn't in it with the last one made there changed the same choice without this PC knowing.
    public IReadOnlyDictionary<string, long> Over { get; init; } = Nothing;
    /// The times it had before, when the clock of this PC was set in between. Others can know it by those. Not in the file.
    public IReadOnlyList<long> Before { get; init; } = [];
    /// It came from another PC, and only its time is of this one. Not in the file either.
    public bool IsTheirs { get; init; }
    /// Whether another change was made by somebody who knew this one.
    public bool IsKnownTo(SyncEntry its) => its.Over.TryGetValue(By, out var at) && (at == At || Before.Contains(at));

    public static readonly IReadOnlyDictionary<string, long> Nothing = new Dictionary<string, long>();
    public bool IsAfter(SyncEntry? its) => its is null || At > its.At || At == its.At && string.CompareOrdinal(By, its.By) > 0;
    public bool IsSame(SyncEntry its) => (At, By, Over.Count) == (its.At, its.By, its.Over.Count) && Over.All(o => its.Over.TryGetValue(o.Key, out var at) && at == o.Value) && JsonNode.DeepEquals(Value, its.Value);
}

/// <summary>What the person changed, and when.</summary>
/// <param name="Was">What stood here before, or null when nobody knows.</param>
internal sealed record SyncChange(long At, JsonNode? Was = null);

/// <summary>What stood here before a choice came from another PC, for the way back.</summary>
/// <param name="Both">It was changed here too, and the other change was later.</param>
/// <param name="Days">On how many other days OmniGraft has looked since. Counted and not reckoned from a time, as a clock can jump.</param>
internal sealed record SyncTaken(JsonNode Was, bool Both, int Days = 0);

/// <summary>What this PC knows about keeping settings the same, in sync.json. Only the entries go into the chosen folder.</summary>
internal sealed record SyncState
{
    public bool On { get; init; }
    public string Folder { get; init; } = "";
    public IReadOnlyList<string> Groups { get; init; } = [];
    /// Made up, and says nothing about this PC.
    public string Id { get; init; } = "";
    /// Of the file as it was written last, and as it is about to be. Another one means that a copy of this folder runs on another PC under the same id.
    public string Mark { get; init; } = "";
    public string Pending { get; init; } = "";
    /// The choices that took part last time. One that joins takes the value of the folder.
    public IReadOnlyList<string> Active { get; init; } = [];
    public IReadOnlyDictionary<string, SyncEntry> Entries { get; init; } = new Dictionary<string, SyncEntry>();
    /// The newest time seen of each choice, also of one that this version can't use.
    public IReadOnlyDictionary<string, long> Known { get; init; } = new Dictionary<string, long>();
    public IReadOnlyDictionary<string, SyncTaken> Taken { get; init; } = new Dictionary<string, SyncTaken>();
    /// The changes of the omnigraft command that are in here already, each with its time. The settings can go on naming them when they can't be saved.
    public IReadOnlyDictionary<string, long> Command { get; init; } = new Dictionary<string, long>();
    /// The day of the last look, for the days above.
    public int Day { get; init; }
    /// The PCs whose files can't be read, and without which the person chose to go on.
    public IReadOnlyList<string> Without { get; init; } = [];
    /// The settings of this PC were reset or restored, which is nobody's wish for the other PCs.
    public bool FellBack { get; init; }
    /// The note itself couldn't be read, so nobody knows whether it was on.
    public bool WasDamaged { get; init; }

    /// What was told last, until the person dismisses it. An update can restart OmniGraft before anybody has seen it.
    public string Said { get; init; } = "";

    public static string NewId() => Guid.NewGuid().ToString("N");
}

/// <summary>The file of one PC in the folder.</summary>
internal sealed record SyncFile(string Id, string Mark, IReadOnlyDictionary<string, SyncEntry> Entries)
{
    public bool HasSame(IReadOnlyDictionary<string, SyncEntry> entries) => Entries.Count == entries.Count && Entries.All(e => entries.TryGetValue(e.Key, out var its) && its.IsSame(e.Value));
}
