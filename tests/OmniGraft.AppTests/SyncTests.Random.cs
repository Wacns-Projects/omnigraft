using System.IO;
using System.Text.Json.Nodes;
using OmniGraft.App;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

public sealed partial class SyncTests
{
    // Any text can stand in the lists, so each change has a value of its own and it can be told which one a PC has. The sound can be a file of the PC, which stays there.
    private static readonly (string Property, Func<Settings, List<string>> Of)[] Lists =
        [("PageOrder", s => s.PageOrder), ("HiddenPages", s => s.HiddenPages), ("HiddenTrayItems", s => s.HiddenTrayItems), ("LimitSound", s => s.LimitSound.Length > 0 ? [s.LimitSound] : [])];
    private static readonly string[] Sounds = ["Alarm01.wav", "Ring01.wav", "tada.wav", "chord.wav", "chimes.wav", "Windows Ding.wav", "Windows Exclamation.wav", "Windows Notify Email.wav", "Windows Notify Calendar.wav", "Windows Notify Messaging.wav"];

    /// Three PCs with a cloud program each, for some hundred steps in any order. What ought to be is reckoned here from who saw what, and not as SyncMerge does it.
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task Whatever_happens_in_whatever_order_all_PCs_end_the_same_and_no_change_is_lost_unsaid(int seed)
    {
        const int epochs = 5, steps = 30, sound = 3;
        var random = new Random(seed);
        var pcs = new[] { a, b, new PC(this, "c") };
        string Mine(PC pc) => Path.Combine(root, "cloud of " + Path.GetFileName(pc.Root));
        // The changes that a value knew of when it was made, with itself, and who made it.
        var (knew, maker, takes) = (new Dictionary<string, HashSet<string>>(), new Dictionary<string, PC>(), new Dictionary<(PC, string), int>());
        // There are only so many sounds, so the same one is chosen again later. That is another change.
        var turn = new Dictionary<string, int>();
        string Change(string value) => $"{value} {turn.GetValueOrDefault(value)}";
        var ownKnew = pcs.ToDictionary(p => p, _ => new HashSet<string>());
        var (log, count, sounds, hour) = (new Queue<string>(), 0, 0, TimeSpan.FromHours(1));
        var real = start;
        var off = pcs.ToDictionary(p => p, _ => TimeSpan.Zero);
        var (isApart, isTroubled) = (pcs.ToDictionary(p => p, _ => false), pcs.ToDictionary(p => p, _ => false));
        var all = Enumerable.Range(0, Lists.Length).ToArray();

        void Say(string what) { log.Enqueue(what); if (log.Count > 60) log.Dequeue(); }
        void Holds(bool its, string what) { if (!its) Assert.Fail($"Assert.That seed {seed}: {what}\nAssert.After {string.Join("\nAssert.After ", log.Chunk(5).Select(l => string.Join("; ", l)))}"); }
        static string Name(PC pc) => Path.GetFileName(pc.Root);
        static string Value(Settings its, int list) => string.Join(",", Lists[list].Of(its));
        static string Text(JsonNode? node) => node is JsonArray many ? string.Join(",", many.Select(m => m!.GetValue<string>())) : node?.GetValue<string>() ?? "";
        static string Noted(PC pc, int list) => Text(pc.Files.Load().Entries.GetValueOrDefault(Lists[list].Property)?.Value);
        static Settings Saved(PC pc) => Settings.From(JsonNode.Parse(pc.Disk)!.AsObject());
        HashSet<string> Knew(PC pc, string value)
        {
            if (value.Length == 0) return [];
            if (value == WindowsSounds.Own) return ownKnew[pc];
            Holds(knew.ContainsKey(value), $"{Name(pc)} has {value}, which nobody chose");
            return knew[value];
        }
        void Bring(PC pc, bool half = false)
        {
            if (isApart[pc]) return;
            var (here, there) = (Path.Combine(Mine(pc), SyncFiles.FolderName), Files);
            Directory.CreateDirectory(there);
            Directory.CreateDirectory(here);
            var own = Path.GetFileName(pc.File);
            if (File.Exists(Path.Combine(here, own))) File.Copy(Path.Combine(here, own), Path.Combine(there, own), true);
            foreach (var file in Directory.GetFiles(there).Where(f => Path.GetFileName(f) != own))
            {
                var text = File.ReadAllText(file);
                File.WriteAllText(Path.Combine(here, Path.GetFileName(file)), half ? text[..random.Next(text.Length)] : text);
            }
        }
        async Task Look(PC pc, bool turnsOn = false, string[]? noted = null)
        {
            pc.Now = real + off[pc];
            var before = all.Select(i => Value(pc.Settings, i)).ToArray();
            var (told, joins) = (pc.Told.Count, turnsOn || pc.Files.Load().Active.Count == 0);
            if (turnsOn) await pc.Its.TurnOnAsync(Mine(pc), Usual); else await pc.Its.LookAsync();
            var (said, isLost) = (string.Join(" ", pc.Told.Skip(told)), false);
            foreach (var i in all)
            {
                var now = Value(pc.Settings, i);
                foreach (var was in new[] { before[i], noted?[i] ?? "" }.Distinct().Where(w => w.Length > 0 && w != now))
                {
                    Say($"{Name(pc)} {i} {was}>{now}");
                    if (was == before[i]) takes[(pc, Lists[i].Property)] = takes.GetValueOrDefault((pc, Lists[i].Property)) + 1;
                    if (joins)
                    {
                        // The window has shown it before, and that it can be put back.
                        Holds(Text(pc.Files.Load().Taken.GetValueOrDefault(Lists[i].Property)?.Was) == was, $"{was} can't be put back after joining with {now}");
                        continue;
                    }
                    Holds(was != WindowsSounds.Own || isTroubled[pc] && said.Length > 0, $"an own sound gave way to {now}");
                    if (maker.GetValueOrDefault(was) != pc || Knew(pc, now).Contains(Change(was))) continue;
                    // It only waits, such as for the right clock.
                    if (was != before[i] && Noted(pc, i) == was) continue;
                    // A change of the person here gave way to one that didn't know of it.
                    isLost = true;
                    Holds(said.Length > 0, $"{was} was lost for {now} without a word");
                    if (was == before[i]) Holds(Text(pc.Files.Load().Taken.GetValueOrDefault(Lists[i].Property)?.Was) == was, $"{was} can't be put back after {now}");
                }
            }
            if (said.Length > 0) Say($"{Name(pc)} is told {said}");
            Holds(isLost || isTroubled[pc] || !said.Contains("changed here too"), "a change that wasn't made is said to be lost");
            Holds(isTroubled[pc] || !said.Contains("differed here"), "a change in OmniGraft is said to be none");
        }
        // One that keeps what is noted, saved and shown apart: the person sees only the original ones when the file couldn't be read.
        void Choose(PC pc)
        {
            var list = random.Next(Lists.Length);
            var isSound = list == sound;
            var (shown, noted, saved, property) = (Value(pc.Settings, list), Noted(pc, list), pc.Settings.AreNotOwn ? Value(Saved(pc), list) : null, Lists[list].Property);
            var known = new[] { shown, noted, saved ?? "" }.SelectMany(v => Knew(pc, v)).ToHashSet();
            // What was known before a sound of its own stays known.
            if (isSound && noted.Length == 0) known.UnionWith(ownKnew[pc]);
            if (isSound && random.Next(3) == 0)
            {
                Say($"{Name(pc)} chooses a sound of its own");
                ownKnew[pc] = known;
                pc.Choose(s => (s.LimitSound, s.LimitSoundFile) = (WindowsSounds.Own, @"C:\Sounds\a.wav"));
                return;
            }
            var value = isSound ? Sounds[sounds++ % Sounds.Length] : $"{Name(pc)}{++count}";
            // Whoever sees another list than the noted one adds to it. An order is whole in itself.
            var adds = !isSound && (pc.Settings.AreNotOwn || pc.Files.Load().On && shown != noted);
            string With(string its) => adds && list > 0 && its.Length > 0 ? $"{its},{value}" : adds && its.Length > 0 && its == shown ? $"{its},{value}" : value;
            var made = new[] { With(shown), With(noted), With(saved ?? "") }.Distinct().ToList();
            if (adds && list == 0) made = [With(shown)];
            foreach (var one in made) turn[one] = turn.GetValueOrDefault(one) + 1;
            foreach (var one in made) (knew[one], maker[one]) = ([.. known, .. made.Select(Change)], pc);
            Say($"{Name(pc)} {list} {(adds ? "adds" : "chooses")} {value}");
            pc.Choose(s =>
            {
                if (isSound) { s.LimitSound = value; return; }
                if (!adds) Lists[list].Of(s).Clear();
                Lists[list].Of(s).Add(value);
            });
        }

        foreach (var pc in pcs)
        {
            Directory.CreateDirectory(Mine(pc));
            await pc.Its.TurnOnAsync(Mine(pc), Usual);
        }
        for (var epoch = 0; epoch < epochs; epoch++)
        {
            takes.Clear();
            var changes = 0;
            for (var step = 0; step < steps; step++)
            {
                real += TimeSpan.FromMinutes(random.Next(1, 40));
                var pc = pcs[random.Next(pcs.Length)];
                pc.Now = real + off[pc];
                void Well() => (pc.SavesNothing, pc.Slips.SavesNoNote) = (false, false);
                string[] Notes() => pc.Files.Load().On ? [.. all.Select(i => Noted(pc, i))] : [.. all.Select(_ => "")];
                switch (random.Next(26))
                {
                    case < 8: changes++; Choose(pc); break;
                    case < 14: Bring(pc); await Look(pc); Bring(pc); break;
                    case 14: isApart[pc] = !isApart[pc]; Say($"{Name(pc)} apart {isApart[pc]}"); break;
                    case 15: if (!isApart[pc]) { Say($"{Name(pc)} half"); Bring(pc, half: true); await Look(pc); } break;
                    case 16:
                        off[pc] = random.Next(6) switch { 0 => TimeSpan.FromDays(400), 1 => -TimeSpan.FromDays(9), 2 => TimeSpan.FromDays(1), 3 => -hour, 4 => -TimeSpan.FromDays(2000), _ => TimeSpan.Zero };
                        Say($"{Name(pc)} clock {off[pc].TotalDays:0.#}");
                        break;
                    // One of the two at a time: with both, OmniGraft has said that a choice couldn't be saved, and it is nowhere.
                    case 17 or 18:
                        (pc.SavesNothing, pc.Slips.SavesNoNote) = random.Next(3) switch { 0 => (true, false), 1 => (false, true), _ => (false, false) };
                        isTroubled[pc] |= pc.SavesNothing || pc.Slips.SavesNoNote;
                        Say($"{Name(pc)} saves {!pc.SavesNothing} {!pc.Slips.SavesNoNote}");
                        Bring(pc);
                        await Look(pc);
                        break;
                    case 19: pc.Slips.WritesNothing = !pc.Slips.WritesNothing; break;
                    case 20:
                    {
                        // Whatever only one of them kept is there again after the next look.
                        Say($"{Name(pc)} restarts");
                        var noted = Notes();
                        Well();
                        pc.Restart();
                        await Look(pc, noted: noted);
                        break;
                    }
                    case 21: Say($"{Name(pc)} ends while it writes"); isTroubled[pc] = true; pc.Slips.Written = () => pc.Slips.SavesNoNote = true; await Look(pc); (pc.Slips.Written, pc.Slips.SavesNoNote) = (null, false); break;
                    case 22:
                        Say($"{Name(pc)} starts while its settings are held");
                        Well();
                        pc.RestartWithout("held");
                        break;
                    case 23:
                        Say($"{Name(pc)} starts without its settings");
                        // While this is off, nothing has them any more.
                        if (!pc.Files.Load().On) break;
                        Well();
                        isTroubled[pc] = true;
                        pc.RestartWithout("missing");
                        break;
                    case 24:
                    {
                        if (pc.Files.Load() is not { On: true, Active.Count: > 0 }) break;
                        var list = random.Next(Lists.Length);
                        var value = list == sound ? Sounds[sounds++ % Sounds.Length] : $"{Name(pc)}{++count}";
                        Say($"{Name(pc)} {list} chooses {value} by the command");
                        changes++;
                        var known = Knew(pc, Value(Saved(pc), list)).Concat(Knew(pc, Noted(pc, list) is { Length: > 0 } noticed ? noticed : list == sound ? WindowsSounds.Own : "")).ToList();
                        turn[value] = turn.GetValueOrDefault(value) + 1;
                        (knew[value], maker[value]) = ([.. known, Change(value)], pc);
                        var noted = Notes();
                        noted[list] = "";
                        Well();
                        pc.Command(Lists[list].Property, list == sound ? value : new JsonArray(value));
                        await Look(pc, noted: noted);
                        Holds(isTroubled[pc] || !pc.Its.State.StartsWith("Last") || Knew(pc, Value(pc.Settings, list)).Contains(Change(value)), $"{value} didn't count");
                        break;
                    }
                    case 25:
                        if (pc.Settings.AreNotOwn) break;
                        Well();
                        if (pc.Its.IsOn) { Say($"{Name(pc)} leaves"); pc.Its.TurnOff(); ownKnew[pc] = Value(pc.Settings, sound) == WindowsSounds.Own ? ownKnew[pc] : []; break; }
                        Say($"{Name(pc)} joins");
                        changes++;
                        Bring(pc);
                        await Look(pc, turnsOn: true);
                        break;
                }
            }

            // All is well again, and far from midnight, when the days of the way back are counted.
            real = new DateTimeOffset(real.UtcDateTime.Date, TimeSpan.Zero).AddDays(1.5);
            foreach (var pc in pcs)
            {
                (pc.SavesNothing, pc.Slips.SavesNoNote, pc.Slips.WritesNothing, off[pc], isApart[pc]) = (false, false, false, TimeSpan.Zero, false);
                if (pc.Settings.AreNotOwn) { Say($"{Name(pc)} restarts"); pc.Restart(); }
                if (!pc.Its.IsOn) { Say($"{Name(pc)} joins"); changes++; Bring(pc); await Look(pc, turnsOn: true); }
            }
            for (var round = 0; round < 3; round++)
                foreach (var pc in pcs) { real += TimeSpan.FromMinutes(1); Bring(pc); await Look(pc); Bring(pc); }
            // A file that couldn't be saved is only written with the next change.
            foreach (var pc in pcs) isTroubled[pc] = all.Any(i => Value(Saved(pc), i) != Value(pc.Settings, i));
            foreach (var i in all) Holds(pcs.Select(p => Value(p.Settings, i)).Where(v => v != WindowsSounds.Own).Distinct().Count() <= 1, $"round {epoch}, list {i} ends as {string.Join(" / ", pcs.Select(p => Value(p.Settings, i)))}");
            Holds(takes.Values.All(t => t <= changes), $"round {epoch}: a choice changed {takes.Values.DefaultIfEmpty().Max()} times after {changes} changes");
            var before = pcs.SelectMany(p => new[] { p.Root, p.Place, Mine(p) }.SelectMany(f => Directory.GetFiles(f, "*", SearchOption.AllDirectories))).ToDictionary(f => f, File.ReadAllText);
            foreach (var pc in pcs) { real += TimeSpan.FromSeconds(1); await Look(pc); }
            var changed = before.Where(f => File.ReadAllText(f.Key) != f.Value).Select(f => Path.GetFileName(f.Key)).ToList();
            Holds(changed.Count == 0, $"round {epoch}: {string.Join(", ", changed)} written while nothing changed");
            Holds(pcs.All(p => Directory.GetFiles(Path.Combine(Mine(p), SyncFiles.FolderName)).Length == pcs.Length), $"round {epoch}: a PC became two");
        }
        Assert.True(count > 10);
    }
}
