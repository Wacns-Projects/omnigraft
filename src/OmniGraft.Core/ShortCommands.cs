using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What the short command of an account is and whether it works. Word is "" without one.</summary>
/// <param name="Suggested">A name that could be used.</param>
/// <param name="Folder">Where the files of all short commands are.</param>
/// <param name="IsFound">A terminal opened now searches that folder.</param>
/// <param name="CanAdd">OmniGraft may add the folder to the PATH, once the person agreed.</param>
/// <param name="Problem">Why it doesn't work, although the folder is searched.</param>
/// <param name="Elsewhere">For omnigraft itself, where terminals find another one: without our word, or before it.</param>
public sealed record ShortLook(string Word, string Suggested, string Folder, bool IsFound, bool CanAdd, string? Problem, string? Elsewhere = null);

/// <summary>A word for each account that starts its command from any terminal, such as claude-work.
/// Each is our own program under a second name in one folder (a hard link, which takes no space). It looks up by that name whom it is for. A script
/// couldn't do this: cmd reads the arguments of a .cmd file as commands once more, and Windows PowerShell doesn't run scripts unless the person allowed it.</summary>
public sealed class ShortCommands(AccountStore store)
{
    /// File says which file it is, and Next which one takes its place, written down before that happens. IsLeft is one whose account was removed, until its file is gone too.
    private sealed record Entry(string App, string Account, DateTimeOffset Created, string Word, string File, string? Next = null, bool IsLeft = false)
    {
        public bool Is(Account account) => AccountKey.Fits(account, App, Account, Created);
        public bool IsItself => App.Length == 0;
    }
    /// A file that was taken out of the folder. Windows doesn't delete every program that runs, but it can always be renamed.
    private sealed record Moved(string Name, string Word, string File);
    /// An omnigraft.exe that short commands were made from. The hash still tells it after a backup was restored.
    private sealed record MadeFrom(string File, string Hash);
    /// PathAdded is what we put into the PATH, and PathMade that there was none before. Program is where omnigraft.exe itself is.
    private sealed record Saved(IReadOnlyList<Entry> Commands, string? PathAdded = null, bool PathMade = false)
    {
        public IReadOnlyList<Moved> Aside { get; init; } = [];
        public IReadOnlyList<MadeFrom> Programs { get; init; } = [];
        public string? Program { get; init; }
        /// The person doesn't want omnigraft in terminals, so the installer doesn't make it known again.
        public bool IsUnwanted { get; init; }
        /// The installer made it known, and the window hasn't said so yet.
        public bool IsNews { get; init; }
        /// The line for Tab in the profiles of PowerShell: true once we added it, false when the person doesn't want it.
        public bool? Tab { get; init; }
        public Saved Without(Entry entry) => this with { Commands = [.. Commands.Where(e => e != entry)] };
    }
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal const string FolderName = "short-commands";
    /// The word of the omnigraft command itself, which belongs to no account.
    public const string Itself = "omnigraft";
    public string Folder { get; } = Path.Combine(store.Root, FolderName);
    private string Place => Path.Combine(store.Root, ListName);
    internal const string ListName = "short-commands.json";
    /// Beside our folder, so that no terminal looks there, and on the same drive.
    internal string AsideFolder => Path.Combine(store.Root, FolderName + "-old");
    private string FileOf(string word) => Path.Combine(Folder, word + ".exe");
    private string Searched => store.UserPath?.Searched ?? Environment.GetEnvironmentVariable("PATH") ?? "";

    /// Whether the list says no more than what the installer writes: no account's command, and no choice of a person.
    internal static bool IsOnlyOfInstaller(string list)
    {
        try { return JsonSerializer.Deserialize<Saved>(File.ReadAllText(list), Json) is { IsUnwanted: false, Tab: not false, Commands: [{ IsItself: true }], Aside.Count: 0 }; }
        catch (Exception e) when (e is JsonException or NullReferenceException) { return false; }
    }

    private Saved Read()
    {
        try
        {
            if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return Fresh();
            var saved = JsonSerializer.Deserialize<Saved>(text, Json);
            // A word becomes a path, and the file could have been changed by hand.
            return saved?.Commands is { } all && all.All(e => e is { App: not null, Account: not null, File: not null, Word: not null } && (e.IsItself ? e.Word == Itself : IsPlain(e.Word)))
                && saved is { Aside: not null, Programs: not null } && saved.Aside.All(m => m is { Word: not null, File: not null, Name: not null } && Regex.IsMatch(m.Name, @"^[0-9a-f]{32}\.exe\z")) && saved.Programs.All(k => k is { File: not null, Hash: not null }) ? saved : throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read. It holds the short commands of your accounts, so fix it or move it aside."));
        }
    }

    /// Without a list, nothing says any more what we put into the PATH, as when it was moved aside. Nobody but OmniGraft makes this folder, so exactly it is taken for ours.
    /// The sign before it may have been there already, so that one stays.
    private Saved Fresh()
    {
        var isThere = false;
        Try(() => isThere = store.UserPath?.Read() is { } path && PathText.Remove(path.Text, Folder) is not null);
        return new([], isThere ? Folder : null);
    }

    private void Write(Saved saved) => Files.WriteAtomic(Place, JsonSerializer.Serialize(saved, Json));

    /// Says which file it is, whatever its name. Null when it isn't there.
    internal static string? IdOf(string file)
    {
        if (!File.Exists(file)) return null;
        return Files.IdsIn(Path.GetDirectoryName(file)!).Where(i => i.Key.Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase))
            .Select(i => $"{i.Value.Volume:x}-{i.Value.File:x}").FirstOrDefault("");
    }

    /// The one we made, and not another file of that name. After a backup was restored or on another PC, its content tells.
    private static bool IsOurs(string path, Saved saved, params string?[] files) => IdOf(path) is { } id
        && (id.Length > 0 && files.Contains(id) || saved.Programs.Count > 0 && HashOf(path) is { } hash && saved.Programs.Any(k => k.Hash == hash));

    private bool IsOurs(Entry entry, Saved saved) => IsOurs(FileOf(entry.Word), saved, entry.File, entry.Next);

    private static string? HashOf(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Notes which program the commands are made from now.
    private static Saved Know(Saved saved, string program)
    {
        if (IdOf(program) is not { Length: > 0 } id) return saved;
        if (saved.Program != program) saved = saved with { Program = program };
        return saved.Programs.Any(k => k.File == id) || HashOf(program) is not { } hash ? saved
            : saved with { Programs = [.. saved.Programs.Where(k => k.Hash != hash).TakeLast(4), new(id, hash)] };
    }

    public ShortLook Look(Account account)
    {
        var (saved, searched) = (Read(), Searched);
        var entry = saved.Commands.FirstOrDefault(e => e.Is(account));
        var problem = entry is null ? null : !IsOurs(entry, saved) ? Phrase.Of($"The file of {entry.Word} is missing or was replaced. Save another name, or remove the short command.")
            : Other(entry.Word, searched, first: true) is { } other ? Phrase.Of($"Terminals start another program of that name instead: {other}. Choose another name.") : null;
        return new(entry?.Word ?? "", Suggest(account, saved, searched), Folder, PathText.Has(searched, Folder), store.UserPath is not null, problem);
    }

    /// Whether terminals find the omnigraft command itself, by our folder or without it.
    public ShortLook LookAtItself()
    {
        var (saved, searched) = (Read(), Searched);
        var entry = saved.Commands.FirstOrDefault(e => e.IsItself);
        var other = OtherItself(saved, searched);
        return new(entry?.Word ?? "", Itself, Folder, PathText.Has(searched, Folder), store.UserPath is not null,
            entry is null ? null : other is not null ? Phrase.Of($"Terminals start another omnigraft instead: {other}.") : IsOurs(entry, saved) ? null : Phrase.Of("The file of omnigraft is missing or was replaced. Add it again."), other);
    }

    /// An omnigraft that terminals find without our word, or before it. With the word, the program it was made from is no other one.
    private string? OtherItself(Saved saved, string searched)
    {
        var entry = saved.Commands.FirstOrDefault(e => e.IsItself);
        return Other(Itself, searched, first: entry is not null) is { } file && (entry is null || !Files.Same(file, saved.Program ?? "") && !(IdOf(file) is { Length: > 0 } id && (id == entry.File || id == entry.Next))) ? file : null;
    }

    /// With null for an account that is gone.
    public IReadOnlyList<(string Word, Account? Account)> All()
    {
        var accounts = store.All();
        return Read().Commands.Where(e => !e.IsItself).Select(e => (e.Word, accounts.FirstOrDefault(e.Is))).ToList();
    }

    /// The first that would be taken, as code would become claude-code, which is another tool.
    private string Suggest(Account account, Saved saved, string searched)
    {
        var plain = Suggest(account, Longest);
        return Enumerable.Range(1, 50).Select(n => n == 1 ? plain : $"{Suggest(account, Longest - 3)}-{n}")
            .FirstOrDefault(w => IsPlain(w) && ProblemOf(w, account, saved, searched) is null && (!File.Exists(FileOf(w)) || saved.Commands.Any(e => e.Word == w && e.Is(account)))) ?? plain;
    }

    private static string Suggest(Account account, int most) =>
        Regex.Replace($"{Apps.CliName(account.Provider)}-{account.Name}".ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-') is var word && word.Length > most ? word[..most].Trim('-') : word;

    private const int Longest = 40;
    private static bool IsPlain(string word) => word.Length <= Longest && Regex.IsMatch(word, @"^[a-z0-9]+(-[a-z0-9]+)+\z");
    /// PowerShell has commands that begin with one of these and a hyphen, and takes them first. Those it approves, from Get-Verb.
    private static readonly HashSet<string> Verbs = [.. ("add approve assert backup block build checkpoint clear close compare complete compress confirm connect convert convertfrom convertto copy debug deny deploy disable disconnect dismount edit enable enter exit expand export "
        + "find foreach format get grant group hide import initialize install invoke join limit lock measure merge mount move new open optimize out ping pop protect publish push read receive redo register remove rename repair request reset resize resolve restart restore resume "
        + "revoke save search select send set show skip sort split start step stop submit suspend switch sync tee test trace unblock undo uninstall unlock unprotect unpublish unregister update use wait watch where write").Split(' ')];
    /// What the makers' own tools are called, also where they aren't installed.
    private static readonly string[] Known = ["claude-code", "claude-desktop", "codex-cli", "codex-app", "agy-cli", "antigravity-cli", "antigravity-ide"];

    /// Why a word can't be used, or null. The hyphen keeps it apart from what Windows, cmd and PowerShell have themselves, and from slips such as “claud”.
    private string? ProblemOf(string word, Account account, Saved saved, string searched)
    {
        if (!IsPlain(word)) return Phrase.Of($"Use only letters a to z, digits and at least one hyphen between them, such as {Apps.CliName(account.Provider)}-work. That keeps it apart from other commands.") + " "
            + Phrase.Count(Longest, $"At most 1 character fits.", $"At most {Longest:count} characters fit.");
        var first = word[..word.IndexOf('-')];
        if (first == "git") return Phrase.Of($"Git would take {word} for a command of its own. Choose another name.");
        if (Verbs.Contains(first)) return Phrase.Of($"PowerShell names its own commands like {word}. Begin with another word, such as {Apps.CliName(account.Provider)}.");
        if (Known.Contains(word)) return Phrase.Of($"{word} is the name of another tool. Choose another name.");
        if (saved.Commands.FirstOrDefault(e => e.Word == word && !e.Is(account)) is { } taken)
            return store.All().Any(taken.Is) ? Phrase.Of($"{word} is the short command of another account. Choose another name.")
                : Phrase.Of($"{word} was for an account that isn’t in the list any more. Choose another name, or take it away first: omnigraft alias {word} --remove");
        return Other(word, searched) is { } file ? Phrase.Of($"There is a command called {word} already: {file}. Choose another name.") : null;
    }

    /// A program or script of that name that a terminal finds, other than in our folder. With first, only one that it finds before ours.
    private string? Other(string word, string searched, bool first = false)
    {
        var endings = (Environment.GetEnvironmentVariable("PATHEXT") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Concat([".com", ".exe", ".bat", ".cmd", ".ps1", ""]);
        var folders = PathText.Folders(searched);
        if (first) folders = folders.TakeWhile(f => !Files.Same(f, Folder));
        return folders.Where(f => StartFolder.IsOnDrive(f) && !Files.Same(f, Folder)).SelectMany(f => endings.Select(e => Path.Combine(f, word + e.ToLowerInvariant()))).FirstOrDefault(File.Exists);
    }

    /// Makes or renames the short command of an account. Doesn't touch the PATH.
    /// <param name="program">The full path of omnigraft.exe.</param>
    /// <param name="shown">The word that the person saw, "" for none. When it is another one by now, nothing is changed. Null doesn't ask.</param>
    public string Set(Account account, string word, string program, string? shown = null) => store.Alone(() =>
    {
        account.RefuseIfOnlyRead();
        if (!store.IsListed(account)) throw new GraftException(Phrase.Of("This account was removed meanwhile, so nothing was changed."));
        var saved = Read();
        RefuseIfChanged(saved, account, shown);
        word = word.Trim().ToLowerInvariant();
        if (ProblemOf(word, account, saved, Searched) is { } problem) throw new GraftException(problem);
        Make(saved, new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, word, ""), e => e.Is(account), program);
        return word;
    });

    /// Makes the word omnigraft itself known, by a file like the others. Doesn't touch the PATH.
    public void SetItself(string program) => store.Alone(() =>
    {
        var saved = Read();
        if (OtherItself(saved, Searched) is { } file) throw new GraftException(Phrase.Of($"Terminals find omnigraft already: {file}. Nothing was changed."));
        saved = saved with { IsUnwanted = false };
        Make(saved, new("", "", default, Itself, ""), e => e.IsItself, program);
        return true;
    });

    private static void RefuseIfChanged(Saved saved, Account account, string? shown)
    {
        var now = saved.Commands.FirstOrDefault(e => e.Is(account))?.Word ?? "";
        if (shown is not null && shown != now)
            throw new GraftException(now.Length == 0 ? Phrase.Of($"The short command {shown} was removed meanwhile. Nothing was changed.") : Phrase.Of($"The short command of this account is {now} by now. Nothing was changed."));
    }

    /// The list is written before each step, so that it knows every file of ours whenever this ends. A step that fails is taken back.
    private void Make(Saved saved, Entry made, Func<Entry, bool> isOld, string program)
    {
        var (before, old, file) = (saved, saved.Commands.Where(isOld).ToList(), FileOf(made.Word));
        saved = Know(saved, program);
        if (old is [var same] && same.Word == made.Word && IsOurs(same, saved)) return;
        // Without its entry it is still ours when it is this very program, as after the list was moved aside.
        var isThere = File.Exists(file);
        if (isThere && !old.Any(e => e.Word == made.Word && IsOurs(e, saved)) && !IsOurs(file, saved, IdOf(program))) throw new GraftException(Phrase.Of($"{file} is there already, and OmniGraft didn’t make it. Choose another name, or move that file."));
        made = made with { File = CheckedId(program) };
        if (isThere) made = made with { File = IdOf(file) ?? made.File };
        // One of the same word whose file is missing has nothing to be taken away.
        old.RemoveAll(e => e.Word == made.Word);
        saved = saved with { Commands = [.. saved.Commands.Where(e => !isOld(e) || old.Contains(e)), made] };
        Write(saved);
        if (!isThere)
            try { Link(program, file); }
            catch { Write(before); throw; }
        try
        {
            foreach (var entry in old) Write(saved = Take(saved, entry).Without(entry));
        }
        catch
        {
            // The person keeps what they had.
            try
            {
                Write(saved = Take(saved, made).Without(made));
                Sweep(saved);
            }
            catch (Exception e) when (IsHarmless(e)) { }
            throw;
        }
        Sweep(saved);
    }

    private string CheckedId(string program)
    {
        if (IdOf(program) is not { } id) throw new GraftException(Phrase.Of("The omnigraft command is missing from OmniGraft’s folder. Install OmniGraft again."));
        if (NeedsOthers(program) && !File.Exists(Path.Combine(Folder, PartOf(program)))) throw new GraftException(Phrase.Of("This build of OmniGraft can’t make short commands. Use a released one."));
        return id.Length > 0 ? id : throw new GraftException(Phrase.Of($"A short command can’t be made on this drive, as it doesn’t tell files apart: {Folder}"));
    }

    private static string PartOf(string program) => Path.ChangeExtension(Path.GetFileName(program), ".dll");
    /// Built and not published, it needs the files beside it.
    internal static bool NeedsOthers(string program) => File.Exists(Path.Combine(Path.GetDirectoryName(program)!, PartOf(program)));

    private void Link(string program, string file)
    {
        Directory.CreateDirectory(Folder);
        if (!CreateHardLink(file, program, 0))
            throw new GraftException(Marshal.GetLastPInvokeError() is var code && code is 1 or 17
                ? Phrase.Of($"A short command needs OmniGraft on the same drive as {store.Root}, formatted with NTFS. Move OmniGraft there first.")
                : Phrase.Of($"The short command couldn’t be made in {Folder}. Windows said: {new Win32Exception(code).Message}"));
    }

    /// Takes the file of a command out of our folder, also while it runs. Sweep deletes it. Never a file that isn't ours.
    private Saved Take(Saved saved, Entry entry)
    {
        if (!IsOurs(entry, saved)) return saved;
        var moved = new Moved(Guid.NewGuid().ToString("N") + ".exe", entry.Word, IdOf(FileOf(entry.Word)) ?? "");
        var after = saved with { Aside = [.. saved.Aside, moved] };
        Write(after);
        try
        {
            Directory.CreateDirectory(AsideFolder);
            Files.Retry(() => { File.Move(FileOf(entry.Word), Path.Combine(AsideFolder, moved.Name)); return true; });
            return after;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Write(saved);
            throw new GraftException(Phrase.Of($"Another program uses the file of {entry.Word} now, so nothing was changed. Try again in a moment."));
        }
    }

    /// Deletes what was taken away and doesn't run any more. Windows may let a running one go while the program has other names. But then
    /// omnigraft.exe itself could be left as its last name, which can't be deleted, and an update or uninstalling would fail there.
    private Saved Sweep(Saved saved)
    {
        if (saved.Aside.Count == 0) return saved;
        var running = Processes(saved);
        var left = saved.Aside.Where(m =>
        {
            var file = Path.Combine(AsideFolder, m.Name);
            if (!File.Exists(file)) return false;
            if (running.Any(r => r.Name + ".exe" == m.Name || r.Word.Equals(m.Word, StringComparison.OrdinalIgnoreCase))) return true;
            return IsOurs(file, saved, m.File) && !Try(() => File.Delete(file));
        }).ToList();
        if (left.Count == saved.Aside.Count) return saved;
        Write(saved = saved with { Aside = left });
        if (left.Count == 0) Try(() => Directory.Delete(AsideFolder));
        return saved;
    }

    /// The short commands that run now, with their processes.
    public IReadOnlyList<(string Word, int Process)> Running()
    {
        Saved saved;
        try { saved = Read(); }
        // The files still say what could run.
        catch (GraftException) { saved = new([]); }
        return [.. Processes(saved).Select(p => (p.Word, p.Id))];
    }

    /// Name is what Windows calls the process, which can change when its file is renamed. One that it says no more about counts as running, or its file could be deleted under it.
    private List<(string Name, string Word, int Id)> Processes(Saved saved)
    {
        var names = new[] { Folder, AsideFolder }.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.exe")).Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Concat(saved.Aside.Select(m => m.Word)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<(string, string, int)> found = [];
        if (names.Count == 0) return found;
        var (here, aside) = (Files.Real(Folder), Files.Real(AsideFolder));
        string WordOf(string name) => saved.Aside.FirstOrDefault(m => m.Name.Equals(name + ".exe", StringComparison.OrdinalIgnoreCase))?.Word ?? name;
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                string name;
                try { name = process.ProcessName; }
                catch (InvalidOperationException) { continue; } // It ended.
                if (!names.Contains(name) || ProcessFile.Of(process) is not { } file) continue;
                if (file.Length == 0) found.Add((name, WordOf(name), process.Id));
                else if (Files.Real(Path.GetDirectoryName(file)!) is var folder && (Files.Same(folder, here) || Files.Same(folder, aside)))
                    found.Add((name, WordOf(Path.GetFileNameWithoutExtension(file)), process.Id));
            }
        return found;
    }

    /// Hands back the word that was removed, or null without one. The last one takes our folder out of the PATH.
    /// <param name="shown">As for Set.</param>
    public string? Remove(Account account, string? shown = null) => store.Alone(() =>
    {
        var saved = Read();
        RefuseIfChanged(saved, account, shown);
        return Remove(saved, e => e.Is(account));
    });

    /// By the word alone, as nothing else names one whose account is gone. Null when there is none.
    public string? RemoveWord(string word) => store.Alone(() => Remove(Read(), e => !e.IsItself && e.Word.Equals(word.Trim(), StringComparison.OrdinalIgnoreCase)));

    /// Says whether there was one.
    public bool RemoveItself() => store.Alone(() => Remove(Read() with { IsUnwanted = true, IsNews = false }, e => e.IsItself)) is not null;

    /// Only by the installer, which asks nobody. Says whether it made omnigraft known. It never does so against the person, who may have taken it away before or keeps
    /// the folder of their short commands out of the PATH, nor beside another omnigraft.
    public bool SetUp(string program)
    {
        if (store.UserPath is null || !store.Alone(() => Read() is { IsUnwanted: false, Commands.Count: 0 } saved && OtherItself(saved, Searched) is null)) return false;
        SetItself(program);
        try { AddToPath(); }
        // A word that no terminal finds would look like the choice of a person.
        catch { store.Alone(() => Remove(Read(), e => e.IsItself)); throw; }
        store.Alone(() => { Write(Read() with { IsNews = true }); return true; });
        return true;
    }

    /// What TabProfiles notes about the line for Tab. It stands here, as the installer decides about both.
    public bool? Tab
    {
        get => Read().Tab;
        internal set => store.Alone(() => { Write(Read() with { Tab = value }); return true; });
    }

    public bool CanRead { get { try { Read(); return true; } catch (GraftException) { return false; } } }
    /// Whether terminals find an omnigraft, ours or another. With a list that can't be read, only another one counts.
    internal bool IsStillFound => CanRead ? LookAtItself() is not { Word: "", Elsewhere: null } : Other(Itself, Searched) is not null;

    /// True once after the installer made omnigraft known, for the window to say it.
    public bool TakeNews() => File.Exists(Place) && store.Alone(() =>
    {
        if (Read() is not { IsNews: true } saved) return false;
        Write(saved with { IsNews = false });
        return true;
    });

    private string? Remove(Saved saved, Func<Entry, bool> which)
    {
        var all = saved.Commands.Where(which).ToList();
        if (all.Count == 0) return null;
        foreach (var entry in all) Write(saved = Take(saved, entry).Without(entry));
        if (saved.Commands.Count == 0) saved = LeavePath(saved);
        Sweep(saved);
        return all[0].Word;
    }

    /// Takes out of the PATH what we put there.
    private Saved LeavePath(Saved saved)
    {
        if (TakeFromPath(saved)) Write(saved = saved with { PathAdded = null, PathMade = false });
        return saved;
    }

    private bool TakeFromPath(Saved saved)
    {
        if (saved.PathAdded is not { Length: > 0 } added || store.UserPath is not { } path) return false;
        if (path.Read() is { } now && PathText.Remove(now.Text, added) is { } left) path.Write(left.Length == 0 && saved.PathMade ? null : (left, now.Expands));
        return true;
    }

    /// Adds our folder at the end of the PATH. Only called after the person agreed to it.
    public void AddToPath() => store.Alone(() =>
    {
        if (store.UserPath is not { } path) throw new GraftException(Phrase.Of($"This OmniGraft has a folder of its own, so it leaves your PATH alone. Add this folder to it yourself: {Folder}"));
        var saved = Read();
        if (saved.Commands.Count == 0) throw new GraftException(Phrase.Of("There is no short command yet."));
        if (PathText.Has(path.Searched, Folder)) return false;
        if (Folder.IndexOfAny([';', '%', '"']) >= 0) throw new GraftException(Phrase.Of($"A folder with ; or % in its name can’t be in the PATH: {Folder}"));
        var before = path.Read();
        var (text, added) = PathText.Add(before?.Text, Folder);
        // First, or what we put there could stay for good.
        Write(saved with { PathAdded = added, PathMade = before is null });
        path.Write((text, before?.Expands ?? true));
        return true;
    });

    /// For an account that is removed, by the store, which has its turn already. It is noted first, so that Refresh tries again when it fails. Until then the command says that the account is gone.
    internal void Forget(Account account) => Try(() =>
    {
        var saved = Read();
        if (!saved.Commands.Any(e => e.Is(account))) return;
        Write(saved = saved with { Commands = [.. saved.Commands.Select(e => e.Is(account) ? e with { IsLeft = true } : e)] });
        Remove(saved, e => e.Is(account));
    });

    private static bool IsHarmless(Exception e) => e is GraftException or IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private static bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception e) when (IsHarmless(e)) { return false; }
    }

    /// After an update, so that the files are the new program, also of a command that runs. What couldn't be taken away with its account goes now,
    /// and what was taken away before is deleted once it has ended. An account that is only missing from the list keeps its word, as that list may just be away for repair.
    public void Refresh(string program)
    {
        if (!File.Exists(Place)) return;
        store.Alone(() =>
        {
            var (read, newest) = (Read(), IdOf(program));
            IReadOnlyList<Account>? accounts = null;
            if (read.Commands.Any(e => e.IsLeft)) Try(() => accounts = store.All());
            var saved = Know(read, program);
            if (saved != read) Write(saved);
            foreach (var each in saved.Commands)
            {
                var entry = each;
                if (entry.IsLeft && accounts is not null)
                {
                    if (!accounts.Any(entry.Is)) { Try(() => Write(saved = Take(saved, entry).Without(entry))); continue; }
                    // It wasn't removed after all, or is back.
                    Try(() => Write(saved = With(saved, each, entry = each with { IsLeft = false })));
                }
                var id = IdOf(FileOf(entry.Word));
                if (newest is not { Length: > 0 }) continue;
                else if (id == newest) { if (entry.File != id || entry.Next is not null) Try(() => Write(saved = With(saved, entry, entry with { File = id, Next = null }))); }
                // One that is there and isn't ours stays, too. Nor can there be a link to another drive.
                else if (id is null || id.Split('-')[0] == newest.Split('-')[0] && IsOurs(entry, saved)) Try(() => saved = Renew(saved, entry, program, newest));
            }
            if (saved.Commands.Count == 0) saved = LeavePath(saved);
            Sweep(saved);
            return true;
        });
    }

    private static Saved With(Saved saved, Entry old, Entry now) => saved with { Commands = [.. saved.Commands.Select(e => e == old ? now : e)] };

    private Saved Renew(Saved saved, Entry entry, string program, string newest)
    {
        CheckedId(program);
        // Both are ours until this is done, also when the last time ended half way.
        var next = entry with { File = IdOf(FileOf(entry.Word)) ?? entry.File, Next = newest };
        var before = saved;
        Write(saved = With(saved, entry, next));
        try { saved = Take(saved, next); }
        catch { Write(before); throw; }
        try { Link(program, FileOf(entry.Word)); }
        catch
        {
            // The old one goes on working.
            if (saved.Aside.Count > before.Aside.Count) File.Move(Path.Combine(AsideFolder, saved.Aside[^1].Name), FileOf(entry.Word));
            Write(before);
            throw;
        }
        Write(saved = With(saved, next, entry with { File = newest, Next = null }));
        return saved;
    }

    /// Refreshes now and again every so often, for as long as the window runs.
    public async Task KeepFreshAsync(string program, TimeSpan every, CancellationToken cancel = default)
    {
        while (!cancel.IsCancellationRequested)
        {
            Try(() => Refresh(program));
            Try(() => SessionProgram.Sweep(store.Root, program));
            Try(() => TemporarySession.Sweep(store.Root));
            try { await Task.Delay(every, cancel).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    /// Before OmniGraft is uninstalled. Only what runs now is left, beside our folder, and the list still knows it for the next installation.
    /// Words that another copy of OmniGraft made from its own program stay with it.
    /// <param name="program">The omnigraft.exe that goes.</param>
    public void RemoveAll(string program)
    {
        RemoveAll(program, onlyIts: false);
        Try(() => SessionProgram.Sweep(store.Root, null));
        Try(() => TemporarySession.Sweep(store.Root));
    }

    /// The same in the folder that OmniGraft usually has, for one that is uninstalled with a folder of its own: before that was chosen, the installer may have made omnigraft known from there.
    /// Only words made from this very program go, as another copy can use that folder.
    public static void RemoveFromUsualFolder(string program)
    {
        if (Files.Same(AccountStore.DefaultRoot, AccountStore.UsualRoot)) return;
        new ShortCommands(new AccountStore(AccountStore.UsualRoot) { UserPath = WindowsPath.For(null) }).RemoveMadeFrom(program);
    }

    internal void RemoveMadeFrom(string program) => RemoveAll(program, onlyIts: true);

    private void RemoveAll(string program, bool onlyIts)
    {
        if (!File.Exists(Place) && !Directory.Exists(Folder)) return;
        store.Alone(() =>
        {
            Saved saved;
            try { saved = Read(); }
            // Whose words those are can't be told then.
            catch (GraftException) { if (!onlyIts) RemoveUnlisted(program); return true; }
            var hasOther = onlyIts ? saved.Program is not { } made || !Files.Same(made, program) : saved.Program is { } its && !Files.Same(its, program) && File.Exists(its);
            if (!hasOther) saved = Know(saved, program);
            var id = IdOf(program);
            bool Goes(string word) => !hasOther || id is { Length: > 0 } && IdOf(FileOf(word)) == id;
            if (onlyIts && hasOther && !saved.Commands.Any(e => Goes(e.Word))) return true;
            // Taken out by hand, or never wanted there. Who said no to omnigraft before can have the folder in the PATH for another word, and still means it.
            if (saved.Commands.Count > 0 && store.UserPath is { } path) Try(() => saved = saved with { IsUnwanted = saved.IsUnwanted || !PathText.Has(path.Searched, Folder) });
            saved = saved with { IsNews = false };
            foreach (var entry in saved.Commands.Where(e => Goes(e.Word))) Try(() => Write(saved = Take(saved, entry).Without(entry)));
            // After the list was moved aside, some of our files aren't in it.
            foreach (var word in Unlisted(saved, id).Where(Goes)) Try(() => saved = Take(saved, new("", "", default, word, id ?? "")));
            if (!hasOther || saved.Commands.Count == 0) Try(() => saved = LeavePath(saved));
            Sweep(saved);
            return true;
        });
    }

    internal bool Has(Account account) => Read().Commands.Any(e => e.Is(account));

    /// The names of our own files in the folder, for erasing.
    internal IReadOnlySet<string> OwnFiles()
    {
        try { return Read() is var saved ? [.. saved.Commands.Select(e => e.Word).Concat(Unlisted(saved, null)).Select(w => w + ".exe")] : (HashSet<string>)[]; }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { return new HashSet<string>(); }
    }

    /// Our files that the list doesn't have, by their words.
    private List<string> Unlisted(Saved saved, string? id) => !Directory.Exists(Folder) ? [] :
        [.. Directory.GetFiles(Folder, "*.exe").Where(f => Path.GetFileNameWithoutExtension(f) is var word && (word == Itself || IsPlain(word)) && !saved.Commands.Any(e => e.Word == word) && IsOurs(f, saved, id)).Select(f => Path.GetFileNameWithoutExtension(f)!)];

    /// With a list that can't be read, which stays for the person to mend. As nothing can be noted in it, what runs keeps its place.
    private void RemoveUnlisted(string program)
    {
        var saved = Know(Fresh(), program);
        var running = Processes(saved);
        foreach (var word in Unlisted(saved, IdOf(program)).Where(w => !running.Any(r => r.Word.Equals(w, StringComparison.OrdinalIgnoreCase)))) Try(() => File.Delete(FileOf(word)));
        Try(() => TakeFromPath(saved));
    }

    /// Where omnigraft.exe is installed, for one that was started by its word. Null for any other, or when it isn't there.
    public static string? InstalledFor(string? program)
    {
        if (program is null || Path.GetDirectoryName(program) is not { } folder || !Path.GetFileName(folder).Equals(FolderName, StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            return Files.ReadIfThere(Path.Combine(Path.GetDirectoryName(folder)!, ListName)) is { } text && JsonSerializer.Deserialize<Saved>(text, Json)?.Program is { } its
                && !Files.Same(Path.GetDirectoryName(its) ?? "", folder) && File.Exists(its) ? its : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// The folder of the account has another name. By the store, which has its turn already.
    internal void Follow(Account account, string was)
    {
        try
        {
            var (saved, before) = (Read(), account with { DataDir = was });
            if (saved.Commands.Any(e => e.Is(before))) Write(saved with { Commands = [.. saved.Commands.Select(e => e.Is(before) ? e with { Account = account.DataDir ?? "" } : e)] });
        }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
    }

    /// The word a program was started by, or null for omnigraft itself.
    public static string? CalledBy(string? program) => program is not null && Path.GetFileName(Path.GetDirectoryName(program)) is { } folder && folder.Equals(FolderName, StringComparison.OrdinalIgnoreCase)
        && Path.GetFileNameWithoutExtension(program) is var word && !word.Equals(Itself, StringComparison.OrdinalIgnoreCase) ? word : null;

    /// Whom a word is for. Never another account instead.
    public Account AccountOf(string program)
    {
        var word = CalledBy(program)!;
        if (!Files.Same(Path.GetDirectoryName(program)!, Folder))
            throw new GraftException(Phrase.Of($"{word} belongs to an OmniGraft that keeps its accounts in {Path.GetDirectoryName(Path.GetDirectoryName(program))}, and not in {store.Root}. Nothing was started."));
        if (Read().Commands.FirstOrDefault(e => e.Word.Equals(word, StringComparison.OrdinalIgnoreCase)) is not { } entry)
            throw new GraftException(Phrase.Of($"OmniGraft doesn’t know the short command {word} any more. Nothing was started."));
        return store.All().FirstOrDefault(entry.Is) ?? throw new GraftException(Phrase.Of($"The account that {word} was for isn’t in the list any more. Nothing was started. To take the word away: omnigraft alias {word} --remove"));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CreateHardLink(string file, string existing, nint security);
}

/// <summary>What stays the same when an account is renamed. With the date, or a new account in the folder of a removed one would be taken for it.</summary>
internal static class AccountKey
{
    public static bool Fits(Account account, string app, string folder, DateTimeOffset created) => app == Providers.Key(account.Provider)
        && folder.Equals(account.DataDir ?? "", StringComparison.OrdinalIgnoreCase) && created.UtcTicks == account.Created.UtcTicks;
}
