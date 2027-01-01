using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Everything is in made-up folders, and what would go into the Recycle Bin goes into one of the test.</summary>
public sealed partial class BackupTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly List<string> binned = [];

    public BackupTests() => store = At("own");
    public void Dispose() => temp.Dispose();

    private AccountStore At(string name) => new(temp.At(name))
    {
        Variable = (_, _) => null, Usual = app => new([temp.At("usual", Providers.Key(app), "data")], [temp.At("usual", Providers.Key(app), "home")]),
    };
    private void Bin(string folder) { binned.Add(folder); Directory.Move(folder, Path.Combine(temp.Folder("bin"), $"{binned.Count}")); }
    private Erase.Asks Ask(Func<Account, bool>? runs = null, Func<string, string?>? works = null, Func<string, string?>? bin = null, Func<string, BinState>? room = null) => new(runs ?? (_ => false), works ?? (_ => null), bin ?? (_ => null), room ?? (p => Room(p)));
    /// A bin with much room, which holds what the test put there.
    private BinState Room(string path) => new("T:", 1L << 40, 0, Enumerable.Range(1, binned.Count).Select(n => $"{n}").ToHashSet());
    private EraseWork Work(Erase.Asks? asks = null, Action<string>? bin = null) => new(store, store.Saved().Count, 0, bin ?? (f => Bin(f)), () => asks ?? Ask());
    private void EraseOne(Account account, Erase.Asks? asks = null, Action<string>? bin = null) { var work = Work(asks, bin); try { work.One(account); } finally { work.Over(); } }
    private IReadOnlyList<string> Rest(Action<string>? bin = null) => Erase.Rest(store, bin ?? (f => Bin(f)), new(Room));
    private const string Hex = "0123456789abcdef";
    private Account The(string name, AccountStore? of = null) => (of ?? store).Saved().Single(a => a.Name == name);
    private static Backup With(IReadOnlyList<BackupAccount> accounts) => new(new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero), new() { ["Theme"] = "Dark" }, accounts);
    private string Text(JsonObject its) => temp.File(its.ToJsonString(), "text.omnigraft-backup");

    private void Fill()
    {
        store.Add(Provider.Claude, "work");
        store.Add(Provider.ChatGpt, "team");
        store.Describe(Provider.Claude, "work", "Berlin", "The big one", true, null, ["Paid"]);
        store.Mark(Provider.Claude, "work", "WB", "");
        store.Describe(Provider.Claude, Account.DefaultName, null, "Mine", false, null, []);
    }

    [Fact]
    public void A_backup_comes_out_of_its_file_as_it_went_in()
    {
        Fill();
        var backup = With(store.ForBackup());
        var file = temp.At("a.omnigraft-backup");
        BackupFile.Save(file, backup);
        var back = BackupFile.Read(file);
        Assert.Equal(backup.Accounts!, back.Accounts!);
        Assert.Equal(backup.Made, back.Made);
        Assert.True(BackupFile.HaveSame(backup, back with { Made = default }));
        Assert.False(BackupFile.HaveSame(backup, back with { Accounts = [] }));
        Assert.Contains(back.Accounts!, a => a is { Name: "work", Group: "Berlin", MoreTags: "Paid", Note: "The big one", Initials: "WB", Paused: true });
    }

    [Fact]
    public void It_holds_no_path_and_nothing_from_the_folders()
    {
        Fill();
        foreach (var account in store.Saved())
            foreach (var file in new[] { "auth.json", ".credentials.json", "Cookies", "history.jsonl" }) File.WriteAllText(Path.Combine(account.HomeDir!, file), "SECRET-TOKEN");
        BackupFile.Save(temp.At("a.omnigraft-backup"), With(store.ForBackup()));
        var text = File.ReadAllText(temp.At("a.omnigraft-backup"));
        Assert.DoesNotContain("SECRET", text);
        Assert.DoesNotContain("profiles", text);
        Assert.DoesNotContain(Path.GetFileName(temp.Root), text);
    }

    [Fact]
    public void A_newer_a_damaged_and_a_too_big_file_change_nothing_and_say_so()
    {
        Fill();
        var good = BackupFile.ToJson(With(store.ForBackup()));
        JsonObject Other(Action<JsonObject> change) { var its = (JsonObject)good.DeepClone(); change(its); return its; }
        string Said(string file) => Assert.Throws<GraftException>(() => BackupFile.Read(file)).Message;
        Assert.Contains("newer OmniGraft", Said(Text(Other(o => o["version"] = 2))));
        Assert.Contains("damaged", Said(temp.File(good.ToJsonString()[..^9], "cut.omnigraft-backup")));
        Assert.Contains("damaged", Said(Text(Other(o => o["format"] = "something"))));
        Assert.Contains("damaged", Said(temp.File(new string(' ', BackupFile.Longest + 1), "big.omnigraft-backup")));
        // A folder is one word, whatever a file says.
        foreach (var folder in new[] { @"..\..\elsewhere", @"C:\Windows", "a/b", ".." })
            Assert.Contains("damaged", Said(Text(Other(o => o["accounts"]!.AsArray().Last()!["folder"] = folder))));
        Assert.Contains("couldn’t be opened", Said(temp.At("missing")));
        // What an unknown version of an app or a field brings costs only itself.
        var more = BackupFile.Read(Text(Other(o => { o["surprise"] = 1; o["accounts"]!.AsArray().Add(new JsonObject { ["app"] = "gemini", ["id"] = 5 }); })));
        Assert.Equal(5, more.Accounts!.Count);
        var none = BackupFile.Read(Text(Other(o => o.Remove("accounts"))));
        Assert.Null(none.Accounts);
    }

    [Fact]
    public void Restore_puts_back_names_tags_and_notes_and_leaves_the_rest()
    {
        Fill();
        var saved = store.ForBackup();
        store.Rename(The("work"), "other");
        store.Describe(Provider.Claude, "other", null, null, true, null, []);
        store.Describe(Provider.Claude, Account.DefaultName, null, "Changed", false, null, []);
        store.Add(Provider.Claude, "later");
        var folders = store.Saved().Select(a => a.DataDir!).ToList();

        var plan = store.LookAtRestore(saved);
        Assert.Equal(["name", "tags", "note"], plan.Lines.Single(l => l.Name == "work").Changes);
        Assert.Equal(RestoreKind.Same, plan.Lines.Single(l => l.Name == "team").Kind);
        Assert.Equal(1, plan.Kept);
        Assert.NotNull(The("other"));

        store.Restore(saved);
        Assert.Equal(("Berlin", "Paid", "The big one", "WB"), (The("work").Group, The("work").MoreTags, The("work").Note, The("work").Initials));
        Assert.Equal("Mine", store.All().First(a => a is { IsDefault: true, Provider: Provider.Claude }).Note);
        Assert.NotNull(The("later"));
        Assert.All(folders, f => Assert.True(Directory.Exists(f)));
        Assert.All(store.LookAtRestore(saved).Lines, l => Assert.Equal(RestoreKind.Same, l.Kind));
    }

    [Fact]
    public void Neither_a_restore_nor_an_undo_ends_a_pause()
    {
        store.Add(Provider.ChatGpt, "team");
        var saved = store.ForBackup();
        store.Describe(Provider.ChatGpt, "team", null, null, true, null, []);
        store.Restore(saved);
        Assert.True(The("team").Paused);
        store.Restore(saved, isUndo: true);
        Assert.True(The("team").Paused);
    }

    /// Its login can have been moved to another PC before the account was removed, and a check here would end it there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_account_that_comes_back_with_a_sign_in_comes_back_paused(bool hasSignIn)
    {
        store.Add(Provider.ChatGpt, "team");
        var (saved, was) = (store.ForBackup(), The("team"));
        if (hasSignIn) File.WriteAllText(Path.Combine(was.HomeDir!, "auth.json"), """{"tokens":{"refresh_token":"made-up"}}""");
        store.Remove(was, deleteData: false);
        Assert.Equal((RestoreKind.Back, hasSignIn), store.LookAtRestore(saved).Lines.Where(l => l.Name == "team").Select(l => (l.Kind, l.ComesPaused)).Single());
        Assert.Equal(hasSignIn, store.Restore(saved).Single(l => l.Name == "team").ComesPaused);
        Assert.Equal(hasSignIn, The("team").Paused);
    }

    [Fact]
    public void An_undo_brings_no_account_back_that_was_removed_since()
    {
        Fill();
        var saved = store.ForBackup();
        store.Rename(The("team"), "crew");
        store.Remove(The("work"), deleteData: false);
        Assert.Equal(["team"], store.LookAtRestore(saved, isUndo: true).Lines.Where(l => !l.IsDefault).Select(l => l.Name));
        store.Restore(saved, isUndo: true);
        Assert.Equal(["team"], store.Saved().Select(a => a.Name));
    }

    [Fact]
    public void A_look_at_an_undo_names_those_that_leave()
    {
        Fill();
        var plan = store.LookAtRestore([.. store.ForBackup().Where(a => a.Name != "work")], isUndo: true, new HashSet<string> { AccountFile.IdOf(The("work")) });
        Assert.Equal(RestoreKind.Leaves, plan.Lines.Single(l => l.Name == "work").Kind);
        Assert.Equal((0, "team"), (plan.Kept, plan.After.Single().Name));
    }

    [Fact]
    public void Another_order_is_a_change_of_its_own()
    {
        Fill();
        store.Add(Provider.Claude, "studio");
        var saved = store.ForBackup();
        Assert.False(store.LookAtRestore(saved).ChangesOrder);
        store.Move(Provider.Claude, "studio", "work", after: false);
        var plan = store.LookAtRestore(saved);
        Assert.True(plan.ChangesOrder);
        Assert.All(plan.Lines, l => Assert.Equal(RestoreKind.Same, l.Kind));
        store.Restore(saved);
        Assert.Equal(["work", "studio"], store.Saved().Where(a => a.Provider == Provider.Claude).Select(a => a.Name));
        Assert.False(store.LookAtRestore(saved).ChangesOrder);
    }

    [Fact]
    public void An_account_that_was_removed_comes_back_with_its_folder()
    {
        Fill();
        var (saved, was) = (store.ForBackup(), The("work"));
        store.Remove(was, deleteData: false);
        Assert.Equal(RestoreKind.Back, store.LookAtRestore(saved).Lines.Single(l => l.Name == "work").Kind);
        store.Restore(saved);
        Assert.Equal((was.DataDir, was.Created, was.Note), (The("work").DataDir, The("work").Created, The("work").Note));
        Assert.Equal(["work", "team"], store.Saved().Select(a => a.Name));
    }

    [Fact]
    public void A_folder_of_another_account_with_the_same_name_is_not_taken()
    {
        Fill();
        var (saved, was) = (store.ForBackup(), The("work"));
        store.Remove(was, deleteData: false);
        var folder = Path.GetDirectoryName(was.DataDir!)!;
        Directory.SetCreationTimeUtc(folder, DateTime.UtcNow.AddHours(-3));
        Assert.Equal(RestoreKind.New, store.LookAtRestore(saved).Lines.Single(l => l.Name == "work").Kind);
        store.Restore(saved);
        Assert.NotEqual(was.DataDir, The("work").DataDir);
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public void On_another_PC_the_accounts_are_added_once_and_need_a_sign_in()
    {
        Fill();
        var other = At("other");
        other.Add(Provider.Claude, "work");
        var saved = store.ForBackup();
        var lines = other.Restore(saved);
        Assert.Equal(["work-2", "team"], lines.Where(l => l.Kind == RestoreKind.New).Select(l => l.Name));
        Assert.Equal("The big one", The("work-2", other).Note);
        Assert.StartsWith(other.Root, The("work-2", other).DataDir);
        Assert.Null(The("work", other).Note);
        // Again, as after it was cut off.
        other.Restore(saved);
        Assert.Equal(3, other.Saved().Count);
    }

    [Fact]
    public void Folders_of_other_tools_are_left_out_when_they_are_not_here()
    {
        Fill();
        var saved = store.ForBackup().Select(a => a.Name == "team" ? a with { IsElsewhere = true } : a).ToList();
        var other = At("other");
        Assert.Equal(RestoreKind.LeftOut, other.Restore(saved).Single(l => l.Name == "team").Kind);
        Assert.DoesNotContain(other.Saved(), a => a.Name == "team");
    }

    [Fact]
    public void A_folder_that_is_only_read_is_known_to_belong_to_another_tool()
    {
        var folder = temp.Folder("elsewhere", ".claude");
        File.WriteAllText(Path.Combine(folder, ".credentials.json"), "{}");
        var name = store.Watch(folder, a => new HashSet<string> { a.DataDir ?? "usual" }).Name;
        var saved = store.ForBackup().Single(a => a.Name == name);
        Assert.True(saved is { IsElsewhere: true, Folder: null });
        Assert.Equal(RestoreKind.LeftOut, At("other").Restore([saved]).Single().Kind);
    }

    [Fact]
    public void A_damaged_list_is_kept_aside_and_stops_a_backup()
    {
        Fill();
        var saved = store.ForBackup();
        File.WriteAllText(Path.Combine(store.Root, "accounts.json"), "[{ broken");
        Assert.ThrowsAny<GraftException>(() => store.ForBackup());
        Assert.Equal(["accounts.json"], store.LookAtRestore(saved).Damaged);
        store.Restore(saved);
        Assert.Equal("[{ broken", File.ReadAllText(Path.Combine(store.Root, "accounts.damaged.json")));
        Assert.Equal(["work", "team"], store.Saved().Select(a => a.Name));
    }

    /// A poorer backup would take the place of a good one.
    [Theory]
    [InlineData("accounts.json")]
    [InlineData("defaults.json")]
    [InlineData("tags.json")]
    [InlineData("marks.json")]
    public void Each_damaged_part_of_the_list_stops_a_backup_and_is_kept_aside_by_a_restore(string file)
    {
        Fill();
        var saved = store.ForBackup();
        var path = Path.Combine(store.Root, file);
        Assert.True(File.Exists(path));
        File.WriteAllText(path, "[{ broken");
        Assert.Equal([file], Assert.Throws<DamagedException>(() => store.ForBackup()).Files);
        store.Restore(saved);
        Assert.Equal("[{ broken", File.ReadAllText(Path.ChangeExtension(path, null) + ".damaged.json"));
        Assert.Equal(saved, store.ForBackup());
    }

    [Fact]
    public void A_missing_list_stops_a_backup_while_there_are_folders()
    {
        Assert.Equal(3, store.ForBackup().Count);
        Fill();
        File.Delete(Path.Combine(store.Root, "accounts.json"));
        Assert.Throws<DamagedException>(() => store.ForBackup());
    }

    /// Another program holds it, such as a virus scanner. It is as good as ever.
    [Fact]
    public void A_list_that_cannot_be_opened_is_never_taken_for_damaged()
    {
        Fill();
        var saved = store.ForBackup();
        store.Add(Provider.Claude, "later");
        var list = Path.Combine(store.Root, "accounts.json");
        var text = File.ReadAllText(list);
        using (new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None))
            foreach (var use in new Action[] { () => store.Restore(saved), () => store.LookAtRestore(saved), () => store.ForBackup() })
                Assert.IsNotType<DamagedException>(Assert.ThrowsAny<GraftException>(use));
        Assert.Equal(text, File.ReadAllText(list));
        Assert.Empty(Directory.GetFiles(store.Root, "*damaged*"));
    }

    [Fact]
    public void Taking_back_deletes_only_folders_that_are_still_empty()
    {
        store.Add(Provider.Claude, "empty");
        store.Add(Provider.Claude, "used");
        store.Add(Provider.Claude, "stays");
        var (empty, used) = (The("empty"), The("used"));
        File.WriteAllText(Path.Combine(used.HomeDir!, "auth"), "x");
        Assert.Equal(0, store.TakeBack(new HashSet<string> { AccountFile.IdOf(empty), AccountFile.IdOf(used) }));
        Assert.Equal(["stays"], store.Saved().Select(a => a.Name));
        Assert.False(Directory.Exists(empty.HomeDir));
        Assert.True(File.Exists(Path.Combine(used.HomeDir!, "auth")));
    }

    [Fact]
    public void Erasing_is_refused_while_an_account_runs()
    {
        Fill();
        Assert.Equal("work", Assert.Single(Erase.Look(store, Ask(a => a.Name == "work")).Blocks).Account!.Name);
        Assert.Contains("Windows", Assert.Single(Erase.Look(store, Ask(a => a.Name == "work" ? throw new GraftException("?") : false)).Blocks).Why);
        Assert.Empty(Erase.Look(store, Ask()).Blocks);
        // A command line in a terminal, or one of which Windows doesn't tell whose it is.
        var folder = Path.GetDirectoryName(The("work").HomeDir!)!;
        Assert.Equal("a command", Assert.Single(Erase.Look(store, Ask(works: f => Files.Same(f, folder) ? "a command" : null)).Blocks).Why);
        Assert.Contains("Windows", Erase.Look(store, Ask(works: _ => throw new IOException())).Blocks[0].Why);
        File.WriteAllText(Path.Combine(store.Root, "accounts.json"), "broken");
        Assert.NotEmpty(Erase.Look(store, Ask()).Blocks);
    }

    [Fact]
    public void An_account_that_was_opened_since_the_question_stays()
    {
        Fill();
        Assert.Contains("a command", Assert.Throws<GraftException>(() => EraseOne(The("work"), Ask(works: _ => "a command"))).Message);
        // Whoever shows it says which account, as names can be hidden.
        Assert.DoesNotContain("work", Assert.Throws<GraftException>(() => EraseOne(The("work"), Ask(_ => true))).Message);
        using (File.Create(Path.Combine(The("work").HomeDir!, "open")))
            Assert.Contains("so it stays", Assert.Throws<GraftException>(() => EraseOne(The("work"))).Message);
        Assert.Equal(["work", "team"], store.Saved().Select(a => a.Name));
        Assert.Empty(binned);
    }

    /// Each of these would stop the work itself half way.
    [Fact]
    public void What_the_bin_would_refuse_is_seen_before_anything_goes()
    {
        Fill();
        var work = The("work");
        IReadOnlyList<EraseBlock> Blocks(Func<string, string?>? bin = null) => Erase.Look(store, Ask(bin: bin)).Blocks;
        Assert.Empty(Blocks());
        Assert.Equal("work", Assert.Single(Blocks(f => f.EndsWith("work") ? "turned off" : null)).Account!.Name);
        Assert.Contains("own files", Assert.Single(Blocks(f => f.EndsWith("accounts.json") ? "turned off" : null)).Why);
        var limits = temp.File("x", "own", "history", $"claude-{Hex}.jsonl");
        // One that can be read, but not moved.
        using (File.OpenRead(limits)) Assert.Contains("using history", Assert.Single(Blocks()).Why);
        // OmniGraft itself reads a model for dictation, and lets go of it when it closes for this.
        using (File.OpenRead(temp.File("x", "own", "speech", "ggml-small.bin"))) Assert.Empty(Blocks());
        using (File.OpenRead(temp.File("x", "own", "profiles", "claude", "work", "home", "a.json"))) Assert.Equal("work", Assert.Single(Blocks()).Account!.Name);
        // Such as that of a terminal.
        using (Files.Hold(work.HomeDir!, Files.Real(work.HomeDir!))) Assert.Equal("work", Assert.Single(Blocks()).Account!.Name);
        Assert.Empty(Blocks());
        // A link to the person's own folder is made again, but one like this couldn't be.
        var link = Path.Combine(work.HomeDir!, "link");
        Files.CreateJunction(link, temp.Folder("elsewhere"));
        Assert.Empty(Blocks());
        Directory.Delete(link);
        // Short enough here, and too long under the name it goes by.
        var start = Path.Combine(work.HomeDir!, "x");
        File.WriteAllText(start + new string('x', RecycleBin.Longest - start.Length), "");
        Assert.Contains("too long", Assert.Single(Blocks()).Why);
        File.Delete(Directory.GetFiles(work.HomeDir!, "xx*").Single());
        start = Path.Combine(temp.Folder("own", "kept", $"claude-{Hex}"), "x");
        File.WriteAllText(start + new string('x', RecycleBin.Longest - start.Length), "");
        Assert.Contains("own files", Assert.Single(Blocks()).Why);
    }

    /// The folder is called as the account, whose name can be hidden.
    [Fact]
    public void What_the_bin_refuses_is_said_without_the_name_of_the_folder() => Assert.DoesNotContain("work", RecycleBin.WhyNot(temp.At("none", "work")));

    /// A variable of Windows leads there, so RecycleLeft wouldn't take it.
    [Fact]
    public void A_folder_that_is_in_use_otherwise_blocks_erasing()
    {
        Fill();
        var home = The("team").HomeDir!;
        var led = new AccountStore(store.Root) { Variable = (name, _) => name == "CODEX_HOME" ? home : null, Usual = store.Usual };
        Assert.Equal("team", Assert.Single(Erase.Look(led, Ask()).Blocks).Account!.Name);
    }

    /// Counted tokens, past limits and start options can't be made again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_is_deleted_for_good_whether_a_folder_goes_or_not(bool goes)
    {
        Fill();
        var work = The("work");
        new AccountStarts(store.Root).Save(work, new() { Options = "--verbose" });
        temp.File("x", "own", "history", $"claude-{Hex}.jsonl");
        string[] All() => [.. new[] { "history", "tokens", "starts.json" }.Select(n => Path.Combine(store.Root, n)).Where(Path.Exists).SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p) : [p]).Select(f => f + File.ReadAllText(f))];
        var before = All();
        Assert.NotEmpty(before);
        if (goes) EraseOne(work); else Assert.Throws<GraftException>(() => EraseOne(work, bin: _ => throw new IOException("no")));
        Assert.Equal(before, All());
        // The note and the tags are in the copy, for the bin.
        Assert.Contains("The big one", File.ReadAllText(Directory.GetFiles(Path.Combine(store.Root, "backups"), "accounts before erasing*").Single()));
        Assert.Contains("Paid", File.ReadAllText(Directory.GetFiles(Path.Combine(store.Root, "backups"), "tags before erasing*").Single()));
        if (!goes) Assert.Equal(("The big one", "Paid", "WB"), (The("work").Note, The("work").MoreTags, The("work").Initials));
    }

    /// The command line's sign-in and conversations are in our folder, only the app's data are in that of the other tool.
    [Fact]
    public void An_imported_account_goes_with_our_folder_and_leaves_that_of_the_other_tool()
    {
        var theirs = temp.File("theirs", "tool", "data", "Cookies");
        var its = store.Import(Provider.Claude, "work", temp.At("tool", "data"));
        File.WriteAllText(Path.Combine(its.HomeDir!, ".credentials.json"), "made up");
        var look = Erase.Look(store, Ask());
        Assert.Empty(look.Blocks);
        Assert.Empty(look.OnlyListed);
        EraseOne(The("work"));
        Assert.Equal("theirs", File.ReadAllText(theirs));
        Assert.True(File.Exists(temp.At("bin", "1", "home", ".credentials.json")));
        Assert.Empty(store.Saved());
    }

    [Fact]
    public void A_running_command_is_told_by_the_folder_it_was_led_to()
    {
        var folder = temp.Folder("own", "profiles", "claude", "work");
        RunningCommands.Entry Led(params string[] to) => new("claude", RunningCommands.FoldersIn(string.Join('\0', to) + "\0\0"));
        Assert.NotNull(RunningCommands.Why(folder, [Led("PATH=x", $"claude_config_dir={folder}\\home")]));
        Assert.NotNull(RunningCommands.Why(folder, [Led($"USERPROFILE={folder}")]));
        Assert.Null(RunningCommands.Why(folder, [Led($"USERPROFILE={temp.Root}", $"CODEX_HOME={folder}-2\\home", $"OTHER={folder}")]));
        Assert.Contains("administrator", RunningCommands.Why(folder, [new("codex", null)]));
    }

    /// Of a real program, as the places in its memory are nothing Windows promises.
    [Fact]
    public void The_variables_of_a_running_program_can_be_read()
    {
        var folder = temp.Folder("own", "profiles", "claude", "work", "home");
        System.Diagnostics.ProcessStartInfo start = new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c pause") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
        start.Environment["CLAUDE_CONFIG_DIR"] = folder;
        using var its = System.Diagnostics.Process.Start(start)!;
        try
        {
            its.StandardOutput.Read();
            var (hasEnded, text) = RunningCommands.VariablesOf(its.Id);
            Assert.False(hasEnded);
            Assert.Contains(folder, RunningCommands.FoldersIn(text!), StringComparer.OrdinalIgnoreCase);
        }
        finally { its.Kill(); its.WaitForExit(); }
        Assert.True(RunningCommands.VariablesOf(its.Id).HasEnded);
    }

    [Fact]
    public void A_folder_that_cannot_go_puts_its_account_back()
    {
        Fill();
        Assert.Throws<GraftException>(() => EraseOne(The("work"), bin: _ => throw new GraftException("no")));
        Assert.Equal(["work", "team"], store.Saved().Select(a => a.Name));
        Assert.True(Directory.Exists(The("work").HomeDir));
    }

    [Fact]
    public void Everything_of_OmniGraft_goes_and_nothing_else()
    {
        Fill();
        var usual = temp.File("mine", "usual", "claude", "home", "auth");
        Assert.Throws<GraftException>(() => Rest());
        foreach (var account in store.Saved()) EraseOne(account);
        foreach (var name in new[] { "settings.json", "tokens.json", "accounts.damaged.json", "accounts.json.0123456789abcdef0123456789abcdef.tmp" }) File.WriteAllText(Path.Combine(store.Root, name), "{}");
        temp.File("x", "own", "kept", $"claude-{Hex}", "a.txt");
        temp.File("x", "own", "history", $"claude-{Hex}.jsonl");
        temp.File("x", "own", "backups", "next.json");
        temp.File("x", "own", "my own notes.txt");
        Assert.Equal(1, Erase.Look(store, Ask()).Conversations);
        // A link among it leads to somebody's folder.
        var linked = temp.File("x", "linked", "precious.txt");
        Files.CreateJunction(Path.Combine(store.Root, "exports"), temp.At("linked"));

        Assert.Equal(["exports", "my own notes.txt"], Rest().Order());
        Assert.Equal([".lock", ".opening.lock", "backups", "exports", "my own notes.txt"], new DirectoryInfo(store.Root).GetFileSystemInfos().Select(i => i.Name).Where(n => n is not ".lock").Append(".lock").Order());
        Assert.Equal(["next.json"], new DirectoryInfo(Path.Combine(store.Root, "backups")).GetFiles().Select(f => f.Name));
        Assert.True(File.Exists(linked) && File.Exists(usual));
        Assert.Equal(3, binned.Count);
    }

    [Fact]
    public void Folder_counts_as_unused_once_everything_was_erased()
    {
        Assert.True(Erase.IsUnused(temp.At("nowhere")));
        Fill();
        temp.File("{}", "own", "settings.json");
        var backup = temp.File("{}", "own", "backups", "2026-12-20 09-00-00.omnigraft-backup");
        Assert.False(Erase.IsUnused(store.Root));
        foreach (var account in store.Saved()) EraseOne(account);
        Assert.False(Erase.IsUnused(store.Root));
        Assert.Empty(Rest());
        Assert.False(File.Exists(backup));
        Assert.True(File.Exists(Path.Combine(store.Root, ".lock")));
        Assert.True(Erase.IsUnused(store.Root));
        temp.File("mine", "own", "my own notes.txt");
        Assert.False(Erase.IsUnused(store.Root));
    }

    [Fact]
    public void Own_files_go_back_when_the_bin_does_not_take_them()
    {
        temp.File("{}", "own", "settings.json");
        temp.File("x", "own", "kept", $"claude-{Hex}", "a.txt");
        temp.File("[]", "own", "accounts.json");
        Assert.Throws<GraftException>(() => Rest(_ => throw new IOException("no")));
        Assert.True(File.Exists(temp.At("own", "settings.json")) && File.Exists(temp.At("own", "kept", $"claude-{Hex}", "a.txt")));
        // And when it was cut off with some of it moved already.
        Directory.CreateDirectory(temp.At("own", Erase.Aside));
        File.Move(temp.At("own", "settings.json"), temp.At("own", Erase.Aside, "settings.json"));
        Assert.Empty(Rest());
        Assert.True(File.Exists(temp.At("bin", "1", "settings.json")) && Directory.Exists(temp.At("bin", "1", "kept", $"claude-{Hex}")));
    }

    /// A new file that no list names would stay behind after erasing.
    [Fact]
    public void Every_file_the_storage_page_knows_can_be_erased()
    {
        foreach (var name in new[] { "accounts.json", "settings.json", "defaults.json", "tags.json", "marks.json", "terminal.json", "starts.json", "short-commands.json", "projects.json", "project-list.json", "setting-sets.json", "services.json", "planned.json", "own-agents.json", "board.json", "asked.json", "assistants", "saved-commands.json", "terminal-page", "computers.json", "phones.json", "skill-origins.json", "tool-sets", "assistant-files", "own-figures.json", "metrics.json", "subscriptions.json", "conversations.json", "harmless.json", "sync.json", "wallpaper.jpg" })
            Assert.Contains(name, Erase.Items);
        var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));
        var named = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\"))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "Path\\.Combine\\((?:\\w+\\.)?(?:Default)?[rR]oot, \"([^\"]+)\"").Select(m => m.Groups[1].Value)).Distinct().ToList();
        Assert.Contains("kept", named);
        Assert.Empty(named.Except(Erase.Items, StringComparer.OrdinalIgnoreCase).Except(["profiles", "backups", ".lock", AccountStore.OpeningLock, "accounts.damaged.json"]));
    }

    /// The window writes the answer again when another form of numbers is chosen.
    [Fact]
    public void How_much_room_is_missing_is_written_the_way_numbers_are_shown()
    {
        Fill();
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new("de-DE");
            var block = Erase.Look(store, Ask(room: _ => new("T:", 2400L << 20, 2399L << 20, new HashSet<string>()))).Blocks.Single();
            Assert.Contains("Properties", block.Why);
            Assert.Equal(("2,4 GB", "2 GB", "25 MB"), (BinWatch.Size(2400L << 20), BinWatch.Size(2L << 30), BinWatch.Size(25 << 20)));
            var full = Erase.Look(store, Ask(room: _ => new("T:", 0, 5L << 30, new HashSet<string>()))).Blocks.Single();
            Assert.Contains("5,1 GB", full.Why);
            System.Globalization.CultureInfo.CurrentCulture = new("en-US");
            Assert.Contains("5.1 GB", full.Why);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    /// Windows deletes the oldest things in a full bin for good, so all of it has to fit at once, beside what the person has in there.
    [Fact]
    public void Nothing_goes_when_the_bin_has_no_room_for_all_of_it()
    {
        Fill();
        foreach (var name in new[] { "work", "team" }) File.WriteAllBytes(Path.Combine(The(name).HomeDir!, "a"), new byte[5 << 20]);
        BinState Of(long most, long used) => new("T:", most << 20, used << 20, new HashSet<string> { "theirs" });
        string? Why(long most, long used) => Erase.Look(store, Ask(room: _ => Of(most, used))).Blocks.SingleOrDefault()?.Why;
        Assert.Null(Why(200, 150));
        // Each of them would fit alone.
        Assert.Contains("room for 25 MB more", Why(175, 150));
        Assert.Contains("open the bin", Why(175, 150));
        Assert.Contains("Properties", Why(20, 0));
        // It holds more than it may, as Windows makes room only later.
        Assert.Contains("room for 0 MB", Why(100, 150));
        Assert.Contains("can’t tell", Erase.Look(store, Ask(room: _ => throw new IOException("?"))).Blocks.Single().Why);
        // It was filled since the question.
        Assert.Contains("room for", Assert.Throws<GraftException>(() => EraseOne(The("work"), Ask(room: _ => Of(160, 150)))).Message);
        Assert.Equal(["work", "team"], store.Saved().Select(a => a.Name));
        Assert.Empty(binned);
    }

    [Fact]
    public void When_something_leaves_the_bin_erasing_stops()
    {
        Fill();
        HashSet<string> items = ["theirs"];
        var lost = false;
        var work = Work(Ask(room: _ => new("T:", 1L << 40, 0, items.ToHashSet())), f => { Bin(f); items.Add(f); if (lost) items.Remove("theirs"); });
        work.One(The("work"));
        lost = true;
        Assert.Throws<BinLostException>(() => work.One(The("team")));
        // It went all the same.
        Assert.Equal((2, 0), (work.GoneAccounts, store.Saved().Count));
        // The next start looks for what was there, and leaves our own files.
        temp.File("{}", "own", "settings.json");
        Assert.Throws<GraftException>(() => Erase.Rest(store, Bin, new(_ => new("T:", 1L << 40, 0, new HashSet<string>()), new Dictionary<string, IReadOnlyList<string>> { ["T:"] = ["theirs"] })));
        Assert.True(File.Exists(temp.At("own", "settings.json")));
    }

    [Theory]
    [InlineData("work.1")]
    [InlineData("work")]
    [InlineData("")]
    public void After_a_cut_the_account_in_hand_is_back_or_counted(string left)
    {
        Fill();
        var (its, mine) = (The("work"), temp.Folder("mine"));
        Files.CreateJunction(Path.Combine(its.HomeDir!, "Documents"), mine);
        var folder = Path.GetDirectoryName(its.HomeDir!)!;
        var work = Work(bin: f => { if (left.Length == 0) Bin(f); else if (left == "work") Directory.Move(f, folder); throw new OutOfMemoryException(); });
        Assert.Throws<OutOfMemoryException>(() => work.One(its));
        Assert.Equal(["team"], store.Saved().Select(a => a.Name));
        var cut = EraseWork.Mend(store)!;
        Assert.Equal((2, left.Length == 0 ? 1 : 0, null), (cut.Accounts, cut.GoneAccounts, cut.Problem));
        Assert.Equal(left.Length == 0 ? ["team"] : ["work", "team"], store.Saved().Select(a => a.Name));
        if (left.Length > 0)
        {
            Assert.Equal(("The big one", "Paid", "WB"), (The("work").Note, The("work").MoreTags, The("work").Initials));
            Assert.True(Directory.Exists(its.DataDir) && Files.IsLink(Path.Combine(its.HomeDir!, "Documents")));
        }
        Assert.True(Directory.Exists(mine));
        Assert.Null(EraseWork.Mend(store));
    }

    /// The person can have OmniGraft's folder in one with other things.
    [Fact]
    public void What_is_not_ours_stays_in_folders_that_are_called_the_same()
    {
        string[] ours = [@"history\claude-0123456789abcdef.jsonl", @"tokens\chatgpt-0123456789abcdef.bin.damaged", @"checks\sign-in-0123456789abcdef.last.json", @"hooks\0123456789abcdef.codex.json", @"icons\claude-work.ico",
            @"deleted\0123456789ab\deletion.json", @"exports\0123456789ab\a.jsonl", @"backups\2026-12-24 09-00-00.omnigraft-backup", @"tokens\claude-0123456789abcdef.bin.0123456789abcdef0123456789abcdef.tmp"];
        string[] theirs = [@"history\book.docx", @"exports\2026\sales.csv", @"icons\logo.ico", @"backups\photos.zip", @"tokens\0123.0123456789abcdef0123456789abcdef.tmp", @"other\a.txt", "a.0123456789abcdef0123456789abcdef.tmp"];
        foreach (var file in ours.Concat(theirs)) temp.File("x", ["own", .. file.Split('\\')]);
        var look = Erase.Look(store, Ask());
        Assert.Empty(look.Blocks);
        Assert.Equal((theirs.Length, 2), (look.Stays, look.Conversations));
        Assert.Equal(theirs.Length, Rest().Count);
        Assert.All(theirs, f => Assert.True(File.Exists(temp.At("own", f)), f));
        Assert.All(ours, f => Assert.False(File.Exists(temp.At("own", f)), f));
        Assert.All(ours, f => Assert.True(File.Exists(temp.At("bin", "1", f)), f));
    }

    /// An agent of Antigravity finds the home folder of its account under the person's own name for it.
    [Fact]
    public void Projects_in_the_home_folder_of_an_account_are_named()
    {
        store.Add(Provider.Antigravity, "lab");
        var home = The("lab").HomeDir!;
        foreach (var file in new[] { @".gemini\a", @"AppData\b", @"my-app\src\main.py", @"my-app\b", "todo.txt" }) temp.File("12345", ["own", "profiles", "antigravity", "lab", "home", .. file.Split('\\')]);
        Files.CreateJunction(Path.Combine(home, "Documents"), temp.Folder("mine"));
        Directory.CreateDirectory(Path.Combine(home, "empty"));
        var its = Assert.Single(Erase.Look(store, Ask()).Others);
        Assert.Equal(("lab", 3, 15L), (its.Account!.Name, its.Files, its.Bytes));
        Assert.Equal(["my-app", "todo.txt"], its.Names);
    }

    /// The person can't close them, and they end by themselves.
    [Fact]
    public void Our_own_checks_are_waited_for()
    {
        var folder = temp.Folder("own", "profiles", "chatgpt", "work");
        RunningCommands.Entry Its(bool ours) => new("codex", [Path.Combine(folder, "home")]) { IsOurs = ours };
        var (looks, waits) = (new Queue<IReadOnlyList<RunningCommands.Entry>>([[Its(true)], [Its(true)], []]), 0);
        Assert.Null(new RunningCommands.OneLook(looks.Dequeue, () => waits++).Why(folder));
        Assert.Equal(2, waits);
        Assert.NotNull(new RunningCommands.OneLook(() => [Its(true), Its(false)], () => waits++).Why(folder));
        Assert.Equal(2, waits);
    }

    [Fact]
    public async Task No_usage_is_read_while_erasing()
    {
        Fill();
        var work = Work();
        Assert.Contains("erasing", (await Assert.ThrowsAsync<GraftException>(async () => await Usage.ReadAsync(The("work"), new(store.Root), store.All()))).Message);
        work.Over();
        Assert.DoesNotContain("erasing", (await Assert.ThrowsAsync<GraftException>(async () => await Usage.ReadAsync(The("team"), new(store.Root), store.All()))).Message);
    }

    /// Windows gives it back under the name that it had in the bin.
    [Fact]
    public void A_folder_from_the_bin_is_found_again_and_gets_its_name_back()
    {
        Fill();
        var (saved, was) = (store.ForBackup(), The("work"));
        File.WriteAllText(Path.Combine(was.HomeDir!, "mine"), "x");
        EraseOne(was);
        var folder = Path.GetDirectoryName(was.HomeDir!)!;
        Directory.Move(temp.At("bin", "1"), folder + ".1");
        var line = store.LookAtRestore(saved).Lines.Single(l => l.Name == "work");
        Assert.Equal((RestoreKind.Back, "work.1"), (line.Kind, line.CalledNow));
        store.Restore(saved);
        Assert.Equal(was.HomeDir, The("work").HomeDir);
        Assert.True(File.Exists(Path.Combine(was.HomeDir!, "mine")));
        Assert.False(Directory.Exists(folder + ".1"));

        // Its name is taken by now.
        store.Remove(The("work"), deleteData: false);
        Directory.Move(folder, folder + ".1");
        store.Add(Provider.Claude, "work");
        store.Restore(saved);
        Assert.Equal(folder + @"-2\home", The("work-2").HomeDir);
        Assert.True(File.Exists(Path.Combine(The("work-2").HomeDir!, "mine")));
        Assert.All(store.LookAtRestore(saved).Lines, l => Assert.Equal(RestoreKind.Same, l.Kind));
    }

    [Fact]
    public void After_an_undo_another_restore_brings_everything_back()
    {
        Fill();
        var (saved, other) = (store.ForBackup(), At("other"));
        other.Restore(saved);
        var work = The("work", other);
        var history = temp.File("limits", "other", "history", Path.GetFileName(new LimitHistory(other.Root).PathOf(work)));
        new AccountStarts(other.Root).Save(work, new() { Options = "--verbose" });
        var starts = File.ReadAllText(temp.At("other", "starts.json"));
        other.TakeBack(saved.Where(s => !s.IsDefault).Select(s => s.Id).ToHashSet());
        Assert.Empty(other.Saved());
        // Nothing was ever done with this one.
        Assert.Equal([Path.GetDirectoryName(work.HomeDir)], Directory.GetDirectories(temp.At("other", "profiles"), "*", SearchOption.AllDirectories).Where(d => Path.GetFileName(d) is "work" or "team"));
        Assert.Equal(("limits", starts), (File.ReadAllText(history), File.ReadAllText(temp.At("other", "starts.json"))));

        Assert.Equal(RestoreKind.Back, other.LookAtRestore(saved).Lines.Single(l => l.Name == "work").Kind);
        other.Restore(saved);
        Assert.Equal((work.HomeDir, work.Created), (The("work", other).HomeDir, The("work", other).Created));
        Assert.Equal("--verbose", new AccountStarts(other.Root).Look(The("work", other)).Options);
        Assert.Equal("limits", File.ReadAllText(history));
    }

    /// Nothing else says that they were there, and Storage would offer to delete them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_a_list_folders_that_the_backup_does_not_know_are_listed_again(bool isDamaged)
    {
        Fill();
        var saved = store.ForBackup();
        store.Add(Provider.Claude, "later");
        if (isDamaged) File.WriteAllText(temp.At("own", "accounts.json"), "broken"); else File.Delete(temp.At("own", "accounts.json"));
        var plan = store.LookAtRestore(saved);
        Assert.Equal((false, 0), (plan.CanUndo, plan.Kept));
        Assert.Equal("later", plan.Lines.Single(l => l.Kind == RestoreKind.Found).Name);
        Assert.Null(store.ForUndo());
        store.Restore(saved);
        Assert.Equal(["later", "team", "work"], store.Saved().Select(a => a.Name).Order());
        Assert.True(The("later").Paused);
        Assert.Empty(store.LeftFolders());
        // As after a cut.
        store.Restore(saved);
        Assert.Equal(3, store.Saved().Count);
    }

    [Fact]
    public void Damaged_tags_do_not_stand_in_the_way_of_an_undo()
    {
        Fill();
        File.WriteAllText(temp.At("own", "tags.json"), "broken");
        Assert.Throws<DamagedException>(store.ForBackup);
        var before = store.ForUndo()!;
        store.Restore([.. before.Select(b => b.Name == "work" ? b with { Note = "Other", Group = "Berlin", MoreTags = "New" } : b)]);
        Assert.Equal(("Other", "New"), (The("work").Note, The("work").MoreTags));
        store.Restore(before, isUndo: true, unread: ["tags.json"]);
        // Nobody knows which tags there were.
        Assert.Equal(("The big one", "New"), (The("work").Note, The("work").MoreTags));
    }
}
