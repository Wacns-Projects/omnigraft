using System.Text.Json.Nodes;

namespace OmniGraft.App;

/// <summary>What came of comparing this PC with the others.</summary>
/// <param name="Settings">With what came from them. Properties says which choices that are.</param>
/// <param name="Both">Those that were changed here too, without the other PC knowing.</param>
/// <param name="Again">Those that differed here although nobody changed them in OmniGraft, and stand again as they were noted.</param>
internal sealed record SyncRound(SyncState State, Settings Settings, IReadOnlyList<string> Properties, IReadOnlyList<string> Both, IReadOnlyList<string> Again);

/// <summary>Joins the choices of several PCs. Each choice stands for itself: the latest change of it counts, and every PC comes to the same answer in whatever order it hears of them.
/// What the person changes on this PC is noted when it happens (Made). Merge never takes a difference for a change.</summary>
internal static class SyncMerge
{
    /// On so many days with OmniGraft open, what came can be put back.
    public const int BackFor = 30;
    /// Clocks differ, and one can be on the wrong day. A time further ahead is a wrong clock or made up, and doesn't count until it has come.
    public static readonly TimeSpan Ahead = TimeSpan.FromDays(2);
    /// This was made later, so a clock before it is wrong, such as one of a PC whose battery is empty.
    public static readonly DateTimeOffset Earliest = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static long LatestAt(DateTimeOffset at) => (at + Ahead).ToUnixTimeMilliseconds();
    public static bool IsAhead(SyncFile file, DateTimeOffset at) => file.Entries.Values.Any(e => e.At > LatestAt(at));

    /// <param name="files">Of the other PCs. Of this one too when it joins, as a reset can have lost what only that file still has.</param>
    /// <param name="canJoin">Not while it isn't known what the others have: this PC's choices would count as the later ones.</param>
    public static SyncRound Merge(SyncState state, Settings now, IReadOnlyList<SyncFile> files, DateTimeOffset at, bool canJoin = true)
    {
        var (values, time, id, wanted) = (SyncGroups.Values(now), at.ToUnixTimeMilliseconds(), state.Id, SyncGroups.Of(state.Groups).ToHashSet());
        state = InTime(Aged(state, at), at);
        var active = wanted.Where(p => canJoin || state.Active.Contains(p)).ToList();
        // One that was changed here while it waited to join is a change like any other.
        var (entries, known, taken) = (state.Entries.Where(e => wanted.Contains(e.Key)).ToDictionary(), state.Known.ToDictionary(), state.Taken.ToDictionary());
        var latest = files.SelectMany(f => f.Entries).Where(e => SyncGroups.Has(e.Key) && e.Value.At <= LatestAt(at)).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.Select(e => e.Value).Aggregate((a, b) => b.IsAfter(a) ? b : a));
        // What stood here unsent before is something else now, and nobody knows since when. Those that join are only new.
        var (unnoted, joined) = (new HashSet<string>(), new HashSet<string>());
        foreach (var property in active)
            // One that names a file of this PC is neither sent nor replaced. Whatever is chosen after it is a change. When something else is noted, that was chosen after it and couldn't be saved.
            if (!values.TryGetValue(property, out var value)) { if (entries.GetValueOrDefault(property) is not { At: > 0 }) entries[property] = Unsent(JsonValue.Create(""), id, entries.GetValueOrDefault(property)); }
            else if (!entries.TryGetValue(property, out var last) || last.At == 0 && !JsonNode.DeepEquals(last.Value, value))
            {
                (last is null ? joined : unnoted).Add(property);
                entries[property] = new(value, latest.ContainsKey(property) || SyncGroups.IsOriginal(property, value) ? 0 : Math.Max(time, known.GetValueOrDefault(property) + 1), id) { Over = Seen(last) };
            }

        var (settings, came, twice, again) = (now, new List<string>(), new List<string>(), new List<string>());
        foreach (var property in active.Where(p => values.ContainsKey(p) || entries[p].At > 0))
        {
            var (mine, value) = (entries[property], values.GetValueOrDefault(property) ?? JsonValue.Create(""));
            var its = latest.TryGetValue(property, out var other) && other.IsAfter(mine) ? other : mine;
            var (stands, noted) = (JsonNode.DeepEquals(value, its.Value), JsonNode.DeepEquals(value, mine.Value));
            if (!stands)
            {
                // Only a newer version can read it. What is here stays here, and theirs stays in their file.
                if (SyncGroups.With(settings, property, its.Value) is not { } next) { entries[property] = Unsent(value, id, mine); continue; }
                settings = next;
                came.Add(property);
                if (!noted || unnoted.Contains(property)) again.Add(property);
            }
            // What was here, also when the settings could be saved last time and the note about it couldn't.
            var was = stands ? mine.Value : value;
            // A file of this PC can't be put back from here.
            if (values.ContainsKey(property) && !JsonNode.DeepEquals(was, its.Value))
            {
                var isOwn = mine.At > 0 && mine.By == id && !mine.IsTheirs;
                var both = isOwn && its != mine && !mine.IsKnownTo(its);
                if (both) twice.Add(property);
                var first = taken.GetValueOrDefault(property);
                // Where it joins, the window has just shown what is here now as the one that can be put back.
                var back = first is null || isOwn || joined.Contains(property) || unnoted.Contains(property) || !stands && !noted ? was : first.Was;
                if (JsonNode.DeepEquals(back, its.Value)) taken.Remove(property);
                else taken[property] = new(back, both || first?.Both == true);
            }
            entries[property] = its;
        }
        foreach (var (property, its) in latest) known[property] = Math.Max(known.GetValueOrDefault(property), its.At);
        return new(state with { Active = active, Entries = entries, Known = known, Taken = taken, Day = taken.Count > 0 ? DayOf(at) : 0 }, settings, came, twice, again);
    }

    /// It stays on this PC, but goes on knowing what it was chosen after. Otherwise the next change that is sent would look like one made without knowing.
    private static SyncEntry Unsent(JsonNode value, string id, SyncEntry? last) => new(value, 0, id) { Over = Seen(last) };
    private static Dictionary<string, long> Seen(SyncEntry? last)
    {
        var all = last?.Over.ToDictionary() ?? [];
        if (last is { At: > 0 }) all[last.By] = last.At;
        return all;
    }

    /// What the person changed on this PC, each with the time it was done. It is put into what is noted, as the settings here can be poorer than that when their file was lost or couldn't be read.
    public static SyncState Made(SyncState state, IReadOnlyDictionary<string, JsonNode> values, IReadOnlyDictionary<string, SyncChange> changes)
    {
        var (entries, wanted) = (state.Entries.ToDictionary(), SyncGroups.Of(state.Groups));
        foreach (var (property, change) in changes.Where(c => wanted.Contains(c.Key)))
        {
            var (last, known) = (entries.GetValueOrDefault(property), state.Known.GetValueOrDefault(property));
            if (!values.TryGetValue(property, out var value)) { entries[property] = Unsent(JsonValue.Create(""), state.Id, last); continue; }
            if (last is not null) value = Settings.Changed(last.Value, change.Was, value, property);
            if (last is { At: > 0 } && JsonNode.DeepEquals(last.Value, value)) continue;
            entries[property] = new(value, Math.Max(change.At, Math.Max(known, last?.At ?? 0) + 1), state.Id) { Over = Seen(last) };
        }
        return state with { Entries = entries };
    }

    /// Some choices as they were before, as the person's own of now.
    public static SyncState Back(SyncState state, Settings now, IReadOnlyList<string> properties, DateTimeOffset at) =>
        (state.On ? Made(state, SyncGroups.Values(now), properties.ToDictionary(p => p, _ => new SyncChange(at.ToUnixTimeMilliseconds()))) : state) with { Taken = state.Taken.Where(t => !properties.Contains(t.Key)).ToDictionary() };

    private static int DayOf(DateTimeOffset at) => (int)(at.ToUnixTimeSeconds() / 86_400);

    /// Lets go of what can't be put back any more.
    public static SyncState Aged(SyncState state, DateTimeOffset at) => state.Taken.Count == 0 || state.Day == DayOf(at) ? state
        : state with { Day = DayOf(at), Taken = state.Taken.Where(t => t.Value.Days < BackFor).ToDictionary(t => t.Key, t => t.Value with { Days = t.Value.Days + 1 }) };

    /// The clock here was far ahead and is right again. No other PC takes these times, so what was changed then counts from now on.
    private static SyncState InTime(SyncState state, DateTimeOffset at)
    {
        var (latest, time) = (LatestAt(at), at.ToUnixTimeMilliseconds());
        if (!state.Entries.Values.Any(e => e.At > latest) && !state.Known.Values.Any(k => k > latest)) return state;
        var known = state.Known.Where(k => k.Value <= latest).ToDictionary();
        return state with { Known = known, Entries = state.Entries.ToDictionary(e => e.Key, e => e.Value.At <= latest ? e.Value : e.Value with
        {
            At = Math.Max(time, known.GetValueOrDefault(e.Key) + 1), By = state.Id, IsTheirs = e.Value.IsTheirs || e.Value.By != state.Id,
            Before = e.Value.By == state.Id ? [.. e.Value.Before.TakeLast(9), e.Value.At] : [],
            Over = e.Value.By == state.Id ? e.Value.Over : new Dictionary<string, long>(e.Value.Over) { [e.Value.By] = e.Value.At },
        }) };
    }

    /// The folder and the id stay, so that this PC's file can be removed, and so do the way back and what was told.
    public static SyncState Off(SyncState state) => new() { Folder = state.Folder, Groups = state.Groups, Id = state.Id, Mark = state.Mark, Pending = state.Pending, Taken = state.Taken, Day = state.Day, Said = state.Said };
}
