using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What setting it up would do, before anything does.</summary>
/// <param name="Changes">What changes on this PC.</param>
/// <param name="Sent">The names of the choices that this PC puts into its file.</param>
/// <param name="Problem">Why it can't be turned on now, or "".</param>
internal sealed record SyncLook(IReadOnlyList<SettingChange> Changes, IReadOnlyList<string> Sent, int Others, string Problem, string Note)
{
    /// The PCs whose files can't be read. The person can choose to go on without them.
    public IReadOnlyList<string> Blocked { get; init; } = [];
    /// The names of the choices by which this PC would tell less than now.
    public IReadOnlyList<string> Fewer { get; init; } = [];
}

/// <summary>One choice that came from another PC, and what it was here.</summary>
internal sealed record SyncBack(string Property, string Name, string Text, bool Both);

/// <summary>Keeps the settings the same through a folder that the person's own cloud program looks after. It looks there every minute and soon after a change.</summary>
/// <param name="settings">Those in use.</param>
/// <param name="take">Takes these choices of the given settings over and saves them. When they can't be saved, it leaves all as it was and says false.</param>
/// <param name="waits">Why nothing can be done now, or "".</param>
/// <param name="hasDialog">Nothing changes under an open dialog, which could save what it showed before.</param>
/// <param name="hasTyped">Nor under text that isn't saved yet, as the windows then show what is saved.</param>
internal sealed class SyncModel(ISettingsSync files, Func<Settings> settings, Func<Settings, IReadOnlyList<string>, bool> take, Func<string> waits, Func<bool> hasDialog, Func<bool> hasTyped, Func<DateTimeOffset> now, CancellationToken quit) : Observable
{
    private SyncState? state;
    private Func<string> status = () => "", ended = () => "";
    /// Counts what the person chose, so that a look that began before it comes to nothing.
    private int turn, looking = -1, soon;
    /// What was last begun with this PC's file. The next waits for it, as a cloud program can hold it up for long, and it would come after what was chosen since.
    private Task atFile = Task.CompletedTask;
    private bool again, isTaking;
    // The choices as they were after the last change or the last that came. What differs from them was changed on this PC since, as everything else that changes them goes through Take.
    private IReadOnlyDictionary<string, JsonNode> seen = new Dictionary<string, JsonNode>();
    // What the person changed, until it is in the note.
    private readonly Dictionary<string, SyncChange> made = [];
    private IReadOnlyDictionary<string, long> byCommand = new Dictionary<string, long>();

    /// At the start, before the person can change anything.
    public void Begin()
    {
        try { state = files.Load(); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        var its = settings();
        byCommand = its.MadeByCommand.ToDictionary();
        if (state is { On: false }) { its.MadeByCommand.Clear(); return; }
        seen = SyncGroups.Values(its);
        foreach (var (property, at) in byCommand) made[property] = new(at);
    }

    /// Whenever the settings are saved, and before that. What is different since the last time was changed on this PC just now, and is noted with this time, also when OmniGraft ends right after.
    public void Made()
    {
        if (isTaking || state is { On: false }) return;
        var values = SyncGroups.Values(settings());
        var at = Math.Max(1, now().ToUnixTimeMilliseconds());
        foreach (var property in values.Keys.Union(seen.Keys).Where(p => !(values.TryGetValue(p, out var value) && seen.TryGetValue(p, out var before) && JsonNode.DeepEquals(value, before)))) made[property] = new(at, made.TryGetValue(property, out var first) ? first.Was : seen.GetValueOrDefault(property));
        seen = values;
        if (made.Count == 0) return;
        try
        {
            state ??= files.Load();
            if (state.On)
            {
                foreach (var (property, time) in byCommand) if (state.Command.GetValueOrDefault(property) == time && made.GetValueOrDefault(property)?.At == time) made.Remove(property);
                // The person's own value is only in the file, and nothing is noted of it yet. So the next start notes this change, with what the file has by then.
                if (settings().AreNotOwn)
                    foreach (var property in made.Keys.Except(state.Entries.Keys).ToList()) { settings().MadeByCommand[property] = made[property].At; made.Remove(property); }
                var next = SyncMerge.Made(state, seen, made.ToDictionary(m => m.Key, m => m.Value with { At = Math.Clamp(m.Value.At, 1, at) })) with { Command = byCommand.Count > 0 ? byCommand : state.Command };
                // Most of what is saved isn't about these choices.
                if (JsonSerializer.Serialize(next) != JsonSerializer.Serialize(state)) files.Save(next);
                state = next;
            }
            made.Clear();
            if (!settings().AreNotOwn) settings().MadeByCommand.Clear();
        }
        // It is tried again at the next look, the next change and when OmniGraft ends.
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    /// How long a look can take before the page says what it waits for, and how long it waits after a change for the next one.
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(5);
    internal TimeSpan Rest { get; init; } = TimeSpan.FromSeconds(2);

    /// Told when the same choice was changed on two PCs, or this one tells less now. It can happen while nobody looks at the settings.
    public event Action<string>? Told;
    /// The same, also after a restart, until it is dismissed.
    public string Said => Its.Said;
    public void Heard() { if (Said.Length > 0) Keep(Its with { Said = "" }); }

    private SyncState Its => state ?? new();
    public bool IsOn => Its.On;
    public string Folder => Its.Folder;
    public IReadOnlyList<string> Groups => Its.Groups;
    /// A change of the person that is only in memory, and would be taken for none after a restart.
    public bool HasUnsaved => state is not { On: false } && made.Count > 0;
    public string SetUpText => Phrase.Of(IsOn ? "Change…" : "Set up…");
    public string SetUpSpoken => Phrase.Of(IsOn ? "Change which settings are kept the same" : "Set up the same settings on several PCs");
    /// How a folder is called on screen.
    public string Named(string folder) => files.Named(folder) ?? HiddenNames.Folder(folder);
    /// Hands back the folder that stands for the one at the storage service, or why it can't be used.
    public async Task<(string Folder, string Problem)> ConnectAsync(string address, string user, string password, string? region = null)
    {
        try { return (await Task.Run(() => files.Connect(address, user, password, region), quit), ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { return ("", Problem.Describe(e, Phrase.Of("The storage service couldn’t be set up."))); }
    }
    public string Note => IsOn ? files.Named(Folder) is { } host ? Phrase.Of($"Through a folder at {host}") : Phrase.Of($"Through the folder {HiddenNames.Folder(Folder)}") : Phrase.Of("Through a folder that OneDrive, Dropbox, Google Drive or another program of yours keeps the same on your PCs, or through a storage service such as Nextcloud. You see first what goes along.");
    public string State => IsOn ? status() : "";
    /// Not when all is well, as that has a new time every minute.
    public bool StateIsNews { get; private set; }
    /// Each look finds out how it stands, but not what came of putting something back.
    public bool StateSaysAgain { get; private set; } = true;
    public bool EndedSaysAgain => ended().Length == 0;
    /// Beside the button that turned it off.
    public string Ended => ended() is { Length: > 0 } its ? its : IsOn ? ""
        : Its.FellBack ? Phrase.Of("This is off since the settings of this PC were reset or restored, as that was meant for this PC alone. The other PCs keep theirs. To have the same here again, choose Set up.")
        : Its.WasDamaged ? Phrase.Of("OmniGraft’s own note about this was damaged, so it is off. Choose Set up to go on.") : "";
    /// This PC's file may still be in the folder.
    public bool CanRemove => !IsOn && Folder.Length > 0;
    /// This PC's file, which can still be in the folder, or null.
    public string? OwnFile => files.Named(Folder) is { } host ? host : Folder.Length > 0 ? SyncFiles.FileIn(Folder, Its.Id) : null;
    public string RemoveNote => CanRemove ? Phrase.Of($"The one in {files.Named(Folder) ?? HiddenNames.Folder(SyncFiles.PlaceIn(Folder))}. Other PCs keep the settings they have.") : "";

    /// Also while it is off, or a group doesn't go along any more.
    public bool HasBack => Back().Count > 0;
    public string BackNote
    {
        get
        {
            var all = Back();
            var both = all.Where(b => b.Both).Select(b => b.Name).ToList();
            return Joined(Phrase.Count(all.Count, $"1 choice came from another PC.", $"{Numbers.Count(all.Count):count} choices came from another PC."),
                Phrase.Count(SyncMerge.BackFor, $"What was here before can be put back for 1 day.", $"What was here before can be put back for {Numbers.Count(SyncMerge.BackFor):count} days."), both.Count > 0 ? Twice(both) : "");
        }
    }
    private static string Named(IReadOnlyList<string> names) => names.Count switch
    {
        1 => Phrase.Of($"“{names[0]}”"),
        2 => Phrase.Of($"“{names[0]}” and “{names[1]}”"),
        var n => Phrase.Count(n - 1, $"“{names[0]}” and 1 other", $"“{names[0]}” and {Numbers.Count(n - 1):count} others"),
    };
    private static string Twice(IReadOnlyList<string> names) => Phrase.Count(names.Count, $"{Named(names)} was changed here too, and the later change counts.", $"{Named(names)} were changed here too, and the later change counts.");

    /// The names of what is put into this PC's file: only what the person changed.
    private static IReadOnlyList<string> Sent(SyncState its) => [.. SettingsBackup.All.Where(k => its.Entries.TryGetValue(k.Property, out var e) && e.At > 0 && !SyncGroups.IsOriginal(k.Property, e.Value) && SyncGroups.MayGo(k.Property, e.Value)).Select(k => k.Name)];
    /// Those that other PCs wouldn't take.
    private static string Stays(SyncState its) => SyncGroups.Names(its.Entries.Where(e => e.Value.At > 0 && its.Active.Contains(e.Key) && !SyncGroups.MayGo(e.Key, e.Value.Value)).Select(e => e.Key)) is { Count: > 0 } stays
        ? Phrase.Count(stays.Count, $"{Named(stays)} stays on this PC, as it is too long or has signs that other PCs don’t take.", $"{Named(stays)} stay on this PC, as they are too long or have signs that other PCs don’t take.") : "";

    public IReadOnlyList<SyncBack> Back()
    {
        var here = settings();
        return [.. SettingsBackup.All.Where(k => Its.Taken.ContainsKey(k.Property)).Select(k =>
        {
            var was = Its.Taken[k.Property];
            var change = SyncGroups.With(here, k.Property, was.Was) is { } before ? SettingsBackup.Changes(before, here).FirstOrDefault(c => c.Name == k.Name) : null;
            return change is null ? null : new SyncBack(k.Property, k.Name, change.Text, was.Both);
        }).OfType<SyncBack>()];
    }

    /// Read once. Throws when it can't be.
    private async Task KnowAsync()
    {
        if (state is not null) return;
        var its = await Task.Run(files.Load, quit);
        // A change can have needed it meanwhile.
        state ??= its;
    }

    /// When the page is opened.
    public async Task ComeAsync()
    {
        try { await KnowAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException) { return; }
        Changed("");
    }

    private SyncState Candidate(string folder, IReadOnlyList<string> groups, IReadOnlyList<string> without) => IsOn && Files.Same(folder, Folder) ? Its with { Groups = groups, Without = without }
        : new() { On = true, Folder = folder, Groups = groups, Without = without, Id = Its.Id.Length > 0 ? Its.Id : SyncState.NewId(), Mark = Its.Mark, Pending = Its.Pending, Taken = Its.Taken, Day = Its.Day, Said = Its.Said, Command = byCommand.Count > 0 ? byCommand : Its.Command };

    /// Whether some choices are to take part that didn't until now.
    private static bool Joins(SyncState its) => SyncGroups.Of(its.Groups).Except(its.Active).Any();
    /// Nothing is said about these before it is known what the others have, as they would replace it.
    private static bool CanJoin(SyncState its, SyncRead read) => read.IsThere && read.NotYet == 0 && !Blocked(its, read).Any();
    private static IEnumerable<string> Blocked(SyncState its, SyncRead read) => read.Damaged.Concat(read.Newer).Except(its.Without);

    /// <param name="without">The PCs whose files can't be read, and without which the person wants to go on.</param>
    public async Task<SyncLook> LookAtAsync(string folder, IReadOnlyList<string> groups, IReadOnlyList<string>? without = null)
    {
        try
        {
            await KnowAsync();
            if (waits() is { Length: > 0 } why) return Nothing(why);
            if (IsClockWrong) return Nothing(WrongClock);
            if (await Task.Run(() => files.Refuses(folder), quit) is { } refused) return Nothing(refused);
            var its = Candidate(folder, groups, without ?? []);
            var read = await Task.Run(() => files.Read(folder, its.Id), quit);
            if (!read.IsThere) return Nothing(Phrase.Of("This folder can’t be opened now. Choose another one, or try again later."));
            if (read.NotYet > 0) return Nothing(Phrase.Count(read.NotYet, $"1 file there isn’t on this PC yet. Wait until your cloud program is done, then choose the folder again.", $"{Numbers.Count(read.NotYet):count} files there aren’t on this PC yet. Wait until your cloud program is done, then choose the folder again."));
            if (Joins(its) && Blocked(its, read).ToList() is { Count: > 0 } blocked) return Nothing(Joined(LeftOut(read), Phrase.Of("Wait a moment and choose the folder again, or go on without."))) with { Blocked = blocked };
            var here = settings();
            var round = SyncMerge.Merge(its, here, OfOthers(its, read), now());
            var others = read.Files.Count(f => f.Id != its.Id);
            return new(SettingsBackup.Changes(here, round.Settings), Sent(round.State), others, "", Joined(LeftOut(read), LieAhead(its, read), Stays(round.State))) { Fewer = SyncGroups.Fewer(here, round.Settings) };
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Nothing(Problem.Describe(e, Phrase.Of("This folder can’t be used."))); }
        static SyncLook Nothing(string why) => new([], [], 0, why, "");
    }

    private bool IsClockWrong => now() < SyncMerge.Earliest;
    private static string WrongClock => Phrase.Of("Waits, as the clock of this PC is wrong. Set the date and time in Windows.");
    /// Whole sentences, one after the other.
    internal static string Joined(params string[] texts) => string.Join(" ", texts.Where(t => t.Length > 0));
    private static string LeftOut(SyncRead read) => Joined(
        read.Damaged.Count > 0 ? Phrase.Count(read.Damaged.Count, $"1 file there is damaged or not whole yet, and left out until it can be read.", $"{Numbers.Count(read.Damaged.Count):count} files there are damaged or not whole yet, and left out until they can be read.") : "",
        read.Newer.Count > 0 ? Phrase.Count(read.Newer.Count, $"1 file there is from a newer OmniGraft. Update this one to take part again.", $"{Numbers.Count(read.Newer.Count):count} files there are from a newer OmniGraft. Update this one to take part again.") : "");
    private string LieAhead(SyncState its, SyncRead read) => read.Files.Count(f => f.Id != its.Id && SyncMerge.IsAhead(f, now())) is > 0 and var count
        ? Phrase.Count(count, $"1 file there has changes with a date that is still to come, and these don’t count yet. Look whether the clock of each PC is right.", $"{Numbers.Count(count):count} files there have changes with a date that is still to come, and these don’t count yet. Look whether the clock of each PC is right.") : "";

    /// This PC's own file too when it joins.
    private static IReadOnlyList<SyncFile> OfOthers(SyncState its, SyncRead read) => its.Active.Count == 0 ? read.Files : [.. read.Files.Where(f => f.Id != its.Id)];

    public async Task TurnOnAsync(string folder, IReadOnlyList<string> groups, IReadOnlyList<string>? without = null)
    {
        await KnowAsync();
        try { folder = await Task.Run(() => files.Keep(folder), quit); }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { End(() => Problem.Describe(e, Phrase.Of("The storage service couldn’t be saved."))); return; }
        turn++;
        if (IsOn) Made();
        else { made.Clear(); seen = SyncGroups.Values(settings()); }
        if (!Keep(Candidate(folder, groups, without ?? []))) return;
        ended = () => "";
        Say(() => Phrase.Of("Looking at the folder…"));
        await LookAsync();
    }

    /// The window was closed without agreeing.
    public async Task DropAsync()
    {
        try { await Task.Run(() => files.Keep(""), quit); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { }
    }

    public void TurnOff()
    {
        if (!IsOn) return;
        turn++;
        if (Keep(SyncMerge.Off(Its))) End(() => Phrase.Of("This is off now. The settings here stay as they are."));
    }

    public async Task RemoveAsync()
    {
        if (!CanRemove) return;
        var (its, mine) = (Its, ++turn);
        try { await AtFile(() => files.Remove(its.Folder, its)); }
        catch (Exception e) when (e is not OutOfMemoryException) { End(() => Problem.Describe(e, Phrase.Of("This PC’s file couldn’t be removed."))); return; }
        if (mine == turn && Keep(new() { Taken = Its.Taken, Day = Its.Day, Said = Its.Said })) End(() => Phrase.Of("This PC’s file is gone from the folder. The settings here stay as they are."));
    }

    private Task AtFile(Action what) => atFile = After(atFile, () => { what(); return true; });
    /// Whether the one before came to something is not asked here.
    private Task<T> After<T>(Task before, Func<T> what) => Task.Run(async () =>
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        quit.ThrowIfCancellationRequested();
        return what();
    }, quit);

    /// Puts back what was here before. That is a change like any other, so it goes to the other PCs too, unless this is off by now.
    public async Task PutBackAsync(IEnumerable<string> properties)
    {
        await KnowAsync();
        if (waits() is { Length: > 0 } why) { Answer(() => why); return; }
        Made();
        var its = settings();
        var done = new List<string>();
        foreach (var property in properties)
            if (Its.Taken.TryGetValue(property, out var was) && SyncGroups.With(its, property, was.Was) is { } next) { its = next; done.Add(property); }
        if (done.Count == 0) return;
        turn++;
        if (!Together(its, done, SyncMerge.Back(Its, its, done, now()))) { Answer(() => Phrase.Of("This couldn’t be saved, so nothing was put back. Try again in a moment.")); return; }
        if (IsOn) await LookAsync();
        else Answer(() => Phrase.Count(done.Count, $"1 choice is back on this PC.", $"{Numbers.Count(done.Count):count} choices are back on this PC."));
    }
    private void Answer(Func<string> its) { if (IsOn) Say(its, saysAgain: false); else End(its); }

    /// The settings and the note about them, both or neither. If OmniGraft ends between the two, the next look finds that they differ and takes what is noted.
    private bool Together(Settings next, IReadOnlyList<string> properties, SyncState note)
    {
        var before = Settings.From(settings().ToJson());
        if (properties.Count > 0 && !Take(next, properties)) return false;
        if (Keep(note)) return true;
        if (properties.Count > 0) Take(before, properties);
        return false;
    }

    /// Nothing that changes in here is a change of the person.
    private bool Take(Settings next, IReadOnlyList<string> properties)
    {
        isTaking = true;
        try { return take(next, properties); }
        finally { (isTaking, seen) = (false, SyncGroups.Values(settings())); }
    }

    public void KeepAll() => Keep(Its with { Taken = new Dictionary<string, SyncTaken>() });

    /// After a change, once the person is done with it.
    public async void Soon()
    {
        if (!IsOn) return;
        var mine = ++soon;
        try { await Task.Delay(Rest, quit); } catch (OperationCanceledException) { return; }
        if (mine == soon) await LookAsync();
    }

    private bool Keep(SyncState next)
    {
        if (state is not null && JsonSerializer.Serialize(state) == JsonSerializer.Serialize(next)) return true;
        try { files.Save(next); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(() => Problem.Describe(e, Phrase.Of("OmniGraft’s own note about this couldn’t be saved."))); if (!IsOn) End(status); return false; }
        state = next;
        Changed("");
        return true;
    }

    private void Say(Func<string> its, bool isNews = true, bool saysAgain = true)
    {
        (status, StateIsNews, StateSaysAgain) = (its, isNews, saysAgain);
        foreach (var name in new[] { nameof(StateIsNews), nameof(StateSaysAgain), nameof(State) }) Changed(name);
    }
    private void End(Func<string> its) { ended = its; Changed(""); }
    /// Names were hidden or shown, or another clock was chosen.
    public void Again() => Changed("");

    public async Task LookAsync()
    {
        var mine = turn;
        if (looking == mine) { again = true; return; }
        looking = mine;
        try
        {
            do { again = false; await LookOnceAsync(mine); } while (again && mine == turn && !quit.IsCancellationRequested);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { if (mine == turn) Say(() => Problem.Describe(e, Phrase.Of("Looking at the folder failed. OmniGraft tries again every minute."))); }
        finally { if (looking == mine) looking = -1; }
    }

    private async Task LookOnceAsync(int mine)
    {
        await KnowAsync();
        if (mine != turn) return;
        if (!IsOn) { if (waits().Length == 0) Keep(SyncMerge.Aged(Its, now())); return; }
        if (waits() is { Length: > 0 } why) { Say(() => why); return; }
        Made();
        if (IsClockWrong) { Say(() => WrongClock); return; }
        var (folder, id) = (Folder, Its.Id);
        var reading = After(atFile, () => files.Read(folder, id));
        if (await Task.WhenAny(reading, Task.Delay(Patience, quit)) != reading && mine == turn) Say(() => Phrase.Of("Waiting for the folder. Your cloud program may still be bringing a file."));
        var read = await reading;
        if (mine != turn) return;
        if (waits() is { Length: > 0 } late) { Say(() => late); return; }
        // Without the note of it, a change of the person would be taken back.
        Made();
        if (made.Count > 0) { Say(() => Phrase.Of("OmniGraft’s own note about this can’t be saved now, so nothing is exchanged. OmniGraft tries again every minute.")); return; }

        var its = Its;
        if (read is { IsThere: true, NotYet: 0 }) its = its with { Without = [.. its.Without.Intersect(read.Damaged.Concat(read.Newer))] };
        var (isNew, canJoin, isOpen) = (its.Active.Count == 0, CanJoin(its, read), hasDialog());
        if (isNew && !canJoin) { Say(() => !read.IsThere ? Missing : read.NotYet > 0 ? NotYet(read) : Joined(LeftOut(read), GoOn)); return; }
        if (isNew && isOpen) { Say(() => Phrase.Of("Waits until the open dialog is closed.")); return; }
        if (isNew && hasTyped()) { Say(() => Phrase.Of("Waits until what you typed in OmniGraft is saved or cleared.")); return; }
        var own = read.Files.FirstOrDefault(f => f.Id == its.Id);
        // Written, but OmniGraft ended or something was chosen before that was noted.
        if (own is not null && own.Mark == its.Pending) its = its with { Mark = own.Mark };
        if (own is not null && !isNew && own.Mark != its.Mark)
        {
            // OmniGraft's folder was copied to another PC, which writes under the same id. From now on they are two.
            its = its with { Id = SyncState.NewId(), Mark = "", Pending = "" };
            own = null;
        }
        var here = settings();
        var round = SyncMerge.Merge(its, here, OfOthers(its, read), now(), canJoin);
        // What this PC says goes on meanwhile.
        var isHeld = round.Properties.Count > 0 && (isOpen || hasTyped());
        if (isHeld) round = new(its, here, [], [], []);
        // Whoever joins saw it before.
        var fewer = isNew ? [] : SyncGroups.Muted(here, round.Settings);
        var told = Joined(round.Both.Count > 0 ? Twice(SyncGroups.Names(round.Both)) : "",
            round.Again.Count > 0 ? Phrase.Of($"{Named(SyncGroups.Names(round.Again))} differed here without a change in OmniGraft, so what your PCs share counts again.") : "",
            fewer.Count > 0 ? Phrase.Of($"You are told less on this PC now, as another PC changed {Named(fewer)}.") : "");
        if (!Together(round.Settings, round.Properties, told.Length > 0 ? round.State with { Said = told } : round.State)) { Say(() => Phrase.Of("Settings from another PC couldn’t be saved here, so nothing was changed. OmniGraft tries again every minute.")); return; }
        if (told.Length > 0) Told?.Invoke(told);

        var sent = Its.Entries.Where(e => e.Value.At > 0 && Its.Active.Contains(e.Key) && SyncGroups.MayGo(e.Key, e.Value.Value)).ToDictionary();
        // From a newer version that ran here before. They are for whoever knows them.
        foreach (var e in own?.Entries.Where(e => !SyncGroups.Has(e.Key)) ?? []) sent[e.Key] = e.Value;
        var isStuck = false;
        if (read.IsThere && !read.IsOwnUnclear && own?.HasSame(sent) != true)
        {
            var mark = SyncState.NewId();
            if (!Keep(Its with { Pending = mark })) return;
            var file = new SyncFile(Its.Id, mark, sent);
            try { await AtFile(() => files.Write(folder, file)); }
            catch (Exception e) when (e is GraftException or System.IO.IOException or UnauthorizedAccessException) { isStuck = true; }
            // An erasing that began meanwhile took the note away, and it isn't made again.
            if (mine != turn || waits().Length > 0) return;
            if (!isStuck && !Keep(Its with { Mark = mark })) return;
        }
        var (at, count, ahead) = (now(), read.Files.Count(f => f.Id != Its.Id), LieAhead(Its, read));
        var isWaiting = !isHeld && !canJoin && Joins(Its);
        string Trouble() => !read.IsThere ? Missing : Joined(
            isStuck || read.IsOwnUnclear ? Phrase.Of("This PC’s changes can’t be saved in the folder now, so the others don’t get them yet. OmniGraft tries again every minute.") : "",
            !isHeld ? "" : isOpen ? Phrase.Of("Settings from another PC wait until the open dialog is closed.") : Phrase.Of("Settings from another PC wait until what you typed in OmniGraft is saved or cleared."),
            read.NotYet > 0 && !read.IsOwnUnclear ? NotYet(read) : "", LeftOut(read), isWaiting && read.NotYet == 0 ? GoOn : "", ahead, Stays(Its));
        Say(() => !read.IsThere ? Missing : Joined(Trouble(), count == 0 ? Phrase.Of("No other PC has a file there yet. Choose the same folder on your other PCs.") : Others(count), Phrase.Of($"Last looked {Wording.At(at, now())}.")), isNews: Trouble().Length > 0);
    }

    internal static string Others(int count) => Phrase.Count(count, $"1 other PC has a file there.", $"{Numbers.Count(count):count} other PCs have a file there.");
    private static string Missing => Phrase.Of("The folder can’t be opened now. What you change here is kept, and goes along once it is back.");
    private static string GoOn => Phrase.Of("What you turned on here waits for that. To go on without, choose Change.");
    private static string NotYet(SyncRead read) => Phrase.Count(read.NotYet, $"1 file there can’t be opened yet. Your cloud program may still be bringing it.", $"{Numbers.Count(read.NotYet):count} files there can’t be opened yet. Your cloud program may still be bringing them.");
}
