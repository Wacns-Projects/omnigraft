using System.Runtime.InteropServices;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Accounts in a folder that the person made. Whatever OmniGraft does with folders of accounts, nothing in this one, beside it or around it may change.</summary>
[Collection(ProcessEnvironment.Name)]
public sealed class OwnFolderTests : IDisposable
{
    private const string Secret = "made-up-secret";
    public static TheoryData<Provider> Both => [Provider.Kimi, Provider.Grok];

    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly Dictionary<string, string?> before = [];
    private DriveType drive = DriveType.Fixed;
    private string? kimiHome;

    public OwnFolderTests() => store = At("store");

    public void Dispose()
    {
        foreach (var (name, value) in before) Environment.SetEnvironmentVariable(name, value);
        temp.Dispose();
    }

    private void Set(string name, string? value)
    {
        before.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    private AccountStore At(string name) => new(temp.At(name))
    {
        CommandsNow = () => [], DriveOf = _ => drive, Variable = (name, from) => name == "KIMI_CODE_HOME" && from == EnvironmentVariableTarget.User ? kimiHome : null,
        Usual = app => new([], [temp.At("usual", Providers.Key(app))]),
    };

    /// A folder as the app leaves it, in one of the person's, with things of theirs beside it that have the names of ours.
    private string Made(Provider app, string name = "mine")
    {
        var folder = temp.At("person", name);
        temp.File("x", "person", "browser", "edge", "Cookies");
        temp.File("x", "person", "data", "note.txt");
        temp.File("a = 1", "person", name, "config.toml");
        // What a clean-up would take in an app's folder.
        temp.File("{}", "person", name, "Local State");
        temp.File("cache", "person", name, "Cache", "1");
        if (app == Provider.Kimi)
        {
            temp.File($$"""{"access_token":"{{Secret}}","refresh_token":"{{Secret}}"}""", "person", name, "credentials", "kimi-code.json");
            temp.File("{}", "person", name, "sessions", "w", "session_1", "state.json");
            temp.File("{}", "person", name, "sessions", "w", "session_2", "state.json");
        }
        else
        {
            temp.File($$$"""{"https://x":{"key":"{{{Secret}}}"}}""", "person", name, "auth.json");
            temp.File("", "person", name, "logs", "unified.jsonl");
            temp.File("{}", "person", name, "sessions", "w", "1", "summary.json");
        }
        return folder;
    }

    private Account Use(Provider app, string name = "side") => store.UseFolder(app, name, Made(app));
    private static string Refused(Action action) => Assert.Throws<GraftException>(action).Message;
    private string Refused(Provider app, string folder) => Refused(() => store.UseFolder(app, "side", folder));

    /// All of the person's folder, with what is beside it.
    private List<string> Look() => Look(temp.At("person"));
    private static List<string> Look(string folder) => [.. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Select(f =>
    {
        // Windows doesn't keep the times in a folder's listing up to date.
        f.Refresh();
        return $"{f.FullName}|{f.CreationTimeUtc.Ticks}|{f.LastWriteTimeUtc.Ticks}|{(f is FileInfo file ? Convert.ToHexString(File.ReadAllBytes(file.FullName)) : "")}";
    }).Order()];

    private void Unchanged(Action act)
    {
        var was = Look();
        act();
        Assert.Equal(was, Look());
    }

    [Fact]
    public void No_conversation_in_it_is_deleted_or_copied_and_none_comes_into_it()
    {
        var account = store.UseFolder(Provider.Kimi, "side", Made(Provider.Kimi));
        var id = "session_" + Guid.NewGuid().ToString("D");
        var record = Path.Combine(account.HomeDir!, "sessions", "wd_shop_1", id, "agents", "main", "wire.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "{}\n");
        var chat = new Chat(account, id, record, "", temp.Root, default);
        var other = new Account { Provider = Provider.Kimi, Name = "other", DataDir = temp.At("other"), HomeDir = temp.At("other") };
        Assert.Equal((false, false, false), (DeletedChats.CanDelete(chat), ChatCopies.CanCopy(chat), ChatCopies.CanTake(account, chat with { Home = other })));
        // The same in a folder that OmniGraft made.
        var ours = account with { Imported = false };
        Assert.Equal((true, true, true), (DeletedChats.CanDelete(chat with { Home = ours }), ChatCopies.CanCopy(chat with { Home = ours }), ChatCopies.CanTake(ours, chat with { Home = other })));
    }

    // Looking and adding.

    [Theory, MemberData(nameof(Both))]
    public void It_is_used_where_it_is_and_its_sign_in_is_not_opened_for_that(Provider app)
    {
        var folder = Made(app);
        Unchanged(() =>
        {
            // Whoever opens one of these now fails.
            var held = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Select(f => new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.None)).ToList();
            try
            {
                Assert.Equal(new(app, Files.Real(folder), app == Provider.Kimi ? 2 : 1, true, true), store.LookAtFolder(app, folder));
                Assert.Empty(store.Saved());
                var account = store.UseFolder(app, "side", folder + @"\");
                Assert.Equal((true, true, false, Files.Real(folder), Files.Real(folder)), (account.IsPersonsFolder, account.Imported, account.LimitsOnly, account.DataDir, account.HomeDir));
                Assert.Equal(account, Assert.Single(store.Saved()));
                Assert.Contains(account, store.All());
            }
            finally { held.ForEach(h => h.Dispose()); }
        });
        Assert.DoesNotContain(new DirectoryInfo(store.Root).EnumerateFiles("*", SearchOption.AllDirectories), f => File.ReadAllText(f.FullName).Contains(Secret));
        Assert.False(Directory.Exists(Path.Combine(store.Root, "profiles")));
    }

    [Fact]
    public void One_without_a_sign_in_or_conversations_says_so()
    {
        temp.File("", "person", "new", "tui.toml");
        Assert.True(store.LookAtFolder(Provider.Kimi, temp.At("person", "new")) is { Conversations: 0, HasSettings: false, HasSignIn: false });
        temp.File("", "person", "newer", "agent_id");
        Assert.True(store.LookAtFolder(Provider.Grok, temp.At("person", "newer")) is { Conversations: 0, HasSignIn: false });
    }

    [Fact]
    public void What_is_no_such_folder_is_refused_with_the_reason()
    {
        Assert.Contains("no such folder", Refused(Provider.Kimi, temp.At("nowhere")));
        Assert.Contains("Nothing of Kimi", Refused(Provider.Kimi, temp.Folder("empty")));
        Assert.Contains("Nothing of Grok", Refused(Provider.Grok, temp.Folder("empty")));
        var (kimi, grok) = (Made(Provider.Kimi, "k"), Made(Provider.Grok, "g"));
        Assert.Contains("folder of Grok, not of Kimi", Refused(Provider.Kimi, grok));
        Assert.Contains("folder of Kimi, not of Grok", Refused(Provider.Grok, kimi));
        // The one around it.
        Assert.Contains("Nothing of Kimi", Refused(Provider.Kimi, temp.At("person")));
        foreach (var file in new[] { "auth.json", "config.toml", "sessions/2026/12/rollout-1.jsonl" }) temp.File("{}", ["codex", .. file.Split('/')]);
        Assert.Contains("folder of ChatGPT, not of Grok", Refused(Provider.Grok, temp.At("codex")));
        foreach (var file in new[] { "kimi.json", "credentials/kimi-code.json", "sessions/a/b/context.jsonl" }) temp.File("{}", ["older", .. file.Split('/')]);
        Assert.Contains("older Kimi CLI", Refused(Provider.Kimi, temp.At("older")));
        temp.File("{}", "other", "user-settings.json");
        Assert.Contains("another program called grok", Refused(Provider.Grok, temp.At("other")));
        foreach (var app in Enum.GetValues<Provider>().Where(a => !AppParts.CanUseFolder(a))) Assert.Contains("can’t be used for", Refused(app, kimi));
        Assert.Empty(store.Saved());
    }

    [Theory]
    [InlineData(@"\\server\share\kimi", "network")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\me\.kimi-code", "network")]
    [InlineData(@"\\?\UNC\server\share\kimi", "network")]
    [InlineData("kimi", "network")]
    public void One_that_is_not_on_a_drive_is_refused_before_anybody_looks_for_it(string folder, string why) => Assert.Contains(why, Refused(Provider.Kimi, folder));

    [Fact]
    public void One_on_a_drive_that_can_go_away_is_refused()
    {
        var folder = Made(Provider.Kimi);
        drive = DriveType.Network;
        Assert.Contains("network", Refused(Provider.Kimi, folder));
        foreach (var its in new[] { DriveType.Removable, DriveType.CDRom, DriveType.Ram })
        {
            drive = its;
            Assert.Contains("taken out", Refused(Provider.Kimi, folder));
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetShortPathName(string path, StringBuilder into, int size);

    [Fact]
    public void One_that_is_in_the_list_is_found_under_every_name()
    {
        var folder = Made(Provider.Kimi, "a rather long name");
        store.UseFolder(Provider.Kimi, "first", folder);
        Files.CreateJunction(temp.At("link"), folder);
        Files.CreateJunction(temp.At("around"), temp.At("person"));
        foreach (var name in new[] { folder, folder.ToUpperInvariant(), folder + @"\", folder.Replace('\\', '/'), folder + @"\sessions\..", @"\\?\" + folder, temp.At("link"), temp.At("around", "a rather long name") })
            Assert.Contains("in the list already, as Kimi (first)", Refused(Provider.Kimi, name));
        var brief = new StringBuilder(500);
        // Some drives make no short names.
        if (GetShortPathName(folder, brief, brief.Capacity) > 0 && !Files.Same(brief.ToString(), folder)) Assert.Contains("in the list already", Refused(Provider.Kimi, brief.ToString()));
        Assert.Single(store.Saved());
    }

    [Fact]
    public void One_inside_or_around_another_account_or_OmniGraft_is_refused()
    {
        var folder = Made(Provider.Kimi);
        store.UseFolder(Provider.Kimi, "first", folder);
        temp.File("", "person", "mine", "sub", "pager.toml");
        Assert.Contains("inside or around the one of Kimi (first)", Refused(Provider.Grok, temp.At("person", "mine", "sub")));
        temp.File("", "person", "agent_id");
        Assert.Contains("inside or around the one of Kimi (first)", Refused(Provider.Grok, temp.At("person")));
        // Also one that was removed with its files kept.
        var ours = store.Add(Provider.Grok, "ours");
        File.WriteAllText(Path.Combine(ours.HomeDir!, "agent_id"), "");
        store.Remove(Provider.Grok, "ours", deleteData: false);
        Assert.Contains("its own files", Refused(Provider.Grok, ours.HomeDir!));
        temp.File("", "agent_id");
        Assert.Contains("its own files", Refused(Provider.Grok, temp.Root));
    }

    [Fact]
    public void The_one_that_the_app_uses_by_itself_is_refused()
    {
        temp.File("", "usual", "kimi", "tui.toml");
        Assert.Contains("“default”", Refused(Provider.Kimi, temp.At("usual", "kimi")));
        temp.File("", "usual", "kimi", "sub", "agent_id");
        Assert.Contains("that Kimi uses by itself", Refused(Provider.Grok, temp.At("usual", "kimi", "sub")));
        // Saved in Windows since OmniGraft was started.
        kimiHome = Made(Provider.Kimi);
        Assert.Contains("variable KIMI_CODE_HOME", Refused(Provider.Kimi, kimiHome));
        kimiHome = null;
        store.UseFolder(Provider.Kimi, "side", temp.At("person", "mine"));
    }

    [Fact]
    public void One_in_which_the_settings_for_several_PCs_are_written_is_refused()
    {
        var folder = Made(Provider.Kimi);
        void Sync(bool on, string to) => temp.File($$"""{"On":{{(on ? "true" : "false")}},"Folder":{{System.Text.Json.JsonSerializer.Serialize(to)}}}""", "store", "sync.json");
        Sync(true, folder);
        Assert.Contains("several PCs", Refused(Provider.Kimi, folder));
        Sync(false, folder);
        store.LookAtFolder(Provider.Kimi, folder);
        Sync(true, temp.At("person"));
        store.LookAtFolder(Provider.Kimi, folder);
    }

    [Fact]
    public void A_name_has_the_usual_rules_and_a_folder_that_changed_since_is_looked_at_again()
    {
        var folder = Made(Provider.Kimi);
        store.Add(Provider.Kimi, "taken");
        foreach (var name in new[] { "taken", "default", "a b", "" }) Assert.Throws<GraftException>(() => store.UseFolder(Provider.Kimi, name, folder));
        store.LookAtFolder(Provider.Kimi, folder);
        Directory.Move(folder, folder + " moved");
        Assert.Contains("no such folder", Refused(Provider.Kimi, folder));
    }

    /// Such as a second disk that is locked or not connected.
    [Theory, MemberData(nameof(Both))]
    public void While_its_drive_is_away_its_counts_stay_and_nobody_has_signed_out(Provider app)
    {
        var account = Use(app);
        if (app == Provider.Kimi)
            temp.File("""{"type":"usage.record","model":"kimi-code/k3","usage":{"inputOther":1000,"output":50,"inputCacheRead":0,"inputCacheCreation":0},"time":1905000000000}""" + "\n", "person", "mine", "sessions", "w", "session_1", "agents", "main", "wire.jsonl");
        var log = new TokenLog(store.Root);
        var uses = log.Update(account).Uses.Count;
        Assert.Equal(app == Provider.Kimi ? 1 : 0, uses);
        Assert.False(TokenPlaces.IsGone(account));
        // The made-up sign-in of one of them isn't whole, which nobody can call signed out either.
        var signedIn = SignIn.Read(account).SignedIn;
        Assert.NotEqual(false, signedIn);

        Directory.Move(temp.At("person"), temp.At("away"));
        // Start over asks this before it forgets what was counted.
        Assert.True(TokenPlaces.IsGone(account));
        Assert.Null(SignIn.Read(account).SignedIn);
        Assert.Equal((uses, uses), (log.Update(account).Uses.Count, log.Saved(account).Uses.Count));
        Directory.Move(temp.At("away"), temp.At("person"));
        Assert.Equal((false, signedIn), (TokenPlaces.IsGone(account), SignIn.Read(account).SignedIn));
    }

    [Fact]
    public void One_that_the_app_uses_by_itself_since_is_out_of_the_list_and_whoever_asks_is_told_why()
    {
        var account = Use(Provider.Kimi);
        var usual = temp.At("usual", "kimi");
        var now = new AccountStore(store.Root) { CommandsNow = () => [], DriveOf = _ => drive, Variable = (_, _) => null, Usual = app => new([], [app == Provider.Kimi ? account.HomeDir! : usual]) };
        Assert.DoesNotContain(now.All(), a => a.Name == "side");
        foreach (var said in new[]
        {
            Refused(() => now.Find(Provider.Kimi, "SIDE")), Refused(() => now.Add(Provider.Kimi, "side")), Refused(() => now.UseFolder(Provider.Kimi, "side", Made(Provider.Kimi, "other"))),
        })
            Assert.Equal("“side” is in the folder that Kimi uses by itself now, because the variable KIMI_CODE_HOME leads there. So it shows as “default”. Take the variable away to see “side” again.", said);
        Assert.Contains("called 'nobody'", Refused(() => now.Find(Provider.Kimi, "nobody")));
        Assert.Contains("called 'side'", Refused(() => now.Find(Provider.Grok, "side")));
        // Nothing was lost, and it comes back.
        Assert.Equal(account, store.Find(Provider.Kimi, "side"));
        Assert.Contains("already a Kimi account", Refused(() => store.Add(Provider.Kimi, "side")));
    }

    // Everything that deletes, moves, cleans or copies the folder of an account.

    [Theory, MemberData(nameof(Both))]
    public void Removing_the_account_only_takes_it_off_the_list(Provider app)
    {
        Use(app);
        Unchanged(() =>
        {
            Assert.Equal(Account.FolderStays, Refused(() => store.Remove(app, "side", deleteData: true)));
            Assert.Single(store.Saved());
            store.Remove(app, "side", deleteData: false);
            Assert.Empty(store.Saved());
            // It can come back.
            store.UseFolder(app, "again", temp.At("person", "mine"));
        });
    }

    [Theory, MemberData(nameof(Both))]
    public void Renaming_and_describing_it_changes_only_the_list(Provider app)
    {
        var account = Use(app);
        Unchanged(() =>
        {
            store.Rename(app, "side", "client");
            store.Describe(app, "client", "Work", "A note", true, null);
            Assert.Equal((account.HomeDir, "Work"), (store.Find(app, "client").HomeDir, store.Find(app, "client").Group));
        });
    }

    [Theory, MemberData(nameof(Both))]
    public void Its_room_is_measured_alone_and_nothing_is_cleaned(Provider app)
    {
        var account = Use(app);
        Unchanged(() =>
        {
            var space = new Space(store, _ => new([], []), _ => false);
            var its = space.Measure([account], new Progress<SpaceReport>(), default).Accounts.Single();
            Assert.Equal(new DirectoryInfo(account.HomeDir!).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length), its.Use.Total);
            Assert.Equal((0L, 0L), (its.CanFree, its.Use.Of(SpaceKind.Browser)));
            Assert.Equal(0, space.Clean(account).Freed);
        });
    }

    [Theory, MemberData(nameof(Both))]
    public void It_never_has_a_browser_folder_of_ours(Provider app)
    {
        var account = Use(app);
        Assert.False(OwnBrowser.Has(account));
        Assert.Empty(OwnBrowser.Left(account));
    }

    [Theory, MemberData(nameof(Both))]
    public void Erasing_everything_takes_it_off_the_list_and_leaves_it(Provider app)
    {
        var account = Use(app);
        var ours = store.Add(app, "ours");
        List<string> binned = [];
        Unchanged(() =>
        {
            Erase.Asks asks = new(_ => false, _ => null, _ => null, _ => new("T:", 1L << 40, 0, binned.ToHashSet()));
            var look = Erase.Look(store, asks);
            Assert.Equal([account], look.OnlyListed);
            var work = new EraseWork(store, 2, 0, f => { binned.Add(f); Directory.Delete(f, true); }, () => asks);
            foreach (var one in look.Accounts.Concat(look.OnlyListed).DistinctBy(a => a.Name)) work.One(one);
            work.Over();
            Assert.Empty(store.Saved());
        });
        Assert.StartsWith(Path.GetDirectoryName(ours.HomeDir!)!, Assert.Single(binned));
    }

    [Theory, MemberData(nameof(Both))]
    public void It_is_no_folder_of_a_removed_account(Provider app)
    {
        var account = Use(app);
        store.Remove(app, "side", deleteData: false);
        Unchanged(() =>
        {
            Assert.Empty(store.LeftFolders());
            Assert.Throws<GraftException>(() => store.RecycleLeft(account.HomeDir!, _ => Assert.Fail("It went.")));
        });
    }

    [Theory, MemberData(nameof(Both))]
    public void A_backup_has_no_place_for_it_and_a_restore_changes_only_the_list(Provider app)
    {
        var account = Use(app);
        var saved = store.ForBackup();
        Assert.True(saved.Single(a => a.Name == "side") is { IsElsewhere: true, Folder: null });
        Unchanged(() =>
        {
            store.Rename(app, "side", "other");
            store.Restore(saved);
            Assert.Equal(account, Assert.Single(store.Saved()));
            store.Restore(saved, isUndo: true);
            store.Remove(app, "side", deleteData: false);
            foreach (var place in new[] { store, At("another PC") })
            {
                Assert.Equal(RestoreKind.LeftOut, place.Restore(saved).Single(l => l.Name == "side").Kind);
                Assert.Empty(place.Saved());
            }
        });
    }

    [Theory, MemberData(nameof(Both))]
    public void In_a_file_for_another_PC_only_its_name_goes_along(Provider app)
    {
        var account = Use(app);
        var (file, other) = (temp.At("a.omnigraft"), At("another PC"));
        Unchanged(() =>
        {
            AccountFile.Save(store, file, [account], null, false, _ => false, [temp.At("usual", "codex")]);
            Assert.DoesNotContain("person", File.ReadAllText(file));
            var offers = AccountFile.Look(other, file, null, [temp.At("usual", "codex")], temp.At("switcher"));
            var added = Assert.Single(other.AddAll(offers, true, [temp.At("usual", "codex")], _ => false));
            Assert.False(added.IsPersonsFolder);
            Assert.StartsWith(other.Root, added.HomeDir);
            Assert.Empty(Directory.EnumerateFileSystemEntries(added.HomeDir!));
        });
    }

    [Theory]
    [InlineData(Provider.Claude, ".credentials.json", "projects/C--work/1.jsonl", "settings.json")]
    [InlineData(Provider.ChatGpt, "auth.json", "sessions/2026/12/30/rollout-1.jsonl", "config.toml")]
    public void An_app_with_a_window_gets_a_folder_of_ours_for_it(Provider app, params string[] files)
    {
        foreach (var file in files) temp.File("{}", ["person", "mine", .. file.Split('/')]);
        Account its = null!;
        Unchanged(() =>
        {
            Assert.Equal((1, true, true, false), store.LookAtFolder(app, temp.At("person", "mine")) is var look ? (look.Conversations, look.HasSettings, look.HasSignIn, look.IsProfile) : default);
            its = store.UseFolder(app, "side", temp.At("person", "mine"));
            Assert.True(its.IsPersonsFolder && store.Saved().Single().IsPersonsFolder);
            Assert.True(Files.Same(its.HomeDir!, temp.At("person", "mine")) && Files.IsInside(its.DataDir!, store.Root));
            Assert.Equal(its.HomeDir, Launcher.CliPlan(its, @"C:\x\app.exe", []).Environment[AppParts.HomeVariable(app)!]);
            Assert.Equal(its.HomeDir, AccountFolder.Of(its));
            Assert.Contains("in the list already", Refused(app, temp.At("person", "mine")));
            Assert.Contains("yourself", Refused(() => store.Remove(app, "side", deleteData: true)));
            Assert.Empty(store.LeftFolders());
            store.Remove(app, "side", deleteData: false);
        });
        // The one for the window can be cleared away as any other that was left.
        Assert.Equal(store.WindowFolderOf(its), Assert.Single(store.LeftFolders()));
    }

    [Fact]
    public void A_folder_of_the_window_of_Claude_is_used_as_an_imported_one()
    {
        foreach (var file in new[] { "Local State", "config.json", "claude_desktop_config.json" }) temp.File("{}", "person", "window", file);
        var its = store.UseFolder(Provider.Claude, "side", temp.At("person", "window"));
        Assert.True(its is { Imported: true, IsPersonsFolder: false } && Files.Same(its.DataDir!, temp.At("person", "window")) && Files.IsInside(its.HomeDir!, store.Root));
        store.Remove(Provider.Claude, "side", deleteData: true);
        Assert.True(File.Exists(temp.At("person", "window", "config.json")));
        Assert.Contains("Nothing of ChatGPT", Refused(Provider.ChatGpt, temp.At("person", "window")));
    }

    [Fact]
    public void A_profile_of_another_tool_and_a_folder_that_is_only_read_are_not_taken_for_one()
    {
        var claude = store.Import(Provider.Claude, "graft", temp.Folder("graft", "data"));
        Assert.False(claude.IsPersonsFolder || (claude with { HomeDir = claude.DataDir }).IsPersonsFolder);
        var its = Use(Provider.Kimi);
        Assert.False((its with { LimitsOnly = true }).IsPersonsFolder || (its with { Imported = false }).IsPersonsFolder);
    }

    // Opening it.

    [Theory, MemberData(nameof(Both))]
    public void It_is_opened_like_any_other_and_never_made_anew(Provider app)
    {
        var account = Use(app);
        Unchanged(() => Launcher.Prepare(account, temp.Root));
        Assert.Equal(account.HomeDir, Launcher.TerminalPlan(account, @"C:\made up\tool.exe", [], null, _ => { }).Environment[AppParts.HomeVariable(app)!]);
        Directory.Move(account.HomeDir!, account.HomeDir + " moved");
        Assert.Contains("You made this folder yourself", Refused(() => Launcher.Prepare(account, temp.Root)));
        Assert.False(Directory.Exists(account.HomeDir));
    }

    [Theory, MemberData(nameof(Both))]
    public void In_its_terminal_the_default_account_is_still_the_usual_one(Provider app)
    {
        var name = AppParts.HomeVariable(app)!;
        Set(name, null);
        var (account, usual) = (Use(app), TokenRecords.Home(Account.Default(app)));
        // Set by the person, it leads there.
        Set(name, account.HomeDir);
        Assert.Equal(account.HomeDir, TokenRecords.Home(Account.Default(app)));
        // Set by us for this account, it doesn't.
        foreach (var (key, value) in Launcher.TerminalPlan(account, "x", [], null, _ => { }).Environment.Where(e => e.Key.StartsWith("OMNIGRAFT_"))) Set(key, value);
        Assert.Equal(usual, TokenRecords.Home(Account.Default(app)));
        var plan = Launcher.TerminalPlan(Account.Default(app), "x", [], null, _ => { });
        Assert.True(plan.Environment.TryGetValue(name, out var its) && its is null);
        Assert.Null(Launcher.LostHome(Account.Default(app), Environment.GetEnvironmentVariable, _ => null));
    }

    [Fact]
    public void Once_the_app_uses_it_by_itself_it_is_not_there_twice()
    {
        var account = Use(Provider.Kimi);
        var later = new AccountStore(store.Root) { Usual = _ => new([], [account.HomeDir!]) };
        Assert.DoesNotContain(later.All(), a => a.Name == "side");
        Assert.Contains(later.Saved(), a => a.Name == "side");
    }

    // The command.

    [Fact]
    public void The_command_says_what_it_uses_before_it_adds_it()
    {
        var folder = Made(Provider.Kimi);
        Unchanged(() =>
        {
            using var lines = AccountCommands.AddFolder(store, new(["kimi", "side"], []), folder).GetEnumerator();
            Assert.True(lines.MoveNext());
            Assert.Contains(Files.Real(folder), lines.Current);
            Assert.True(lines.MoveNext());
            Assert.Equal("In it: 2 conversations, settings, a sign-in.", lines.Current);
            Assert.Empty(store.Saved());
            Assert.True(lines.MoveNext());
            Assert.Contains("Added Kimi (side)", lines.Current);
            Assert.False(lines.MoveNext());
        });
        Assert.True(Assert.Single(store.Saved()).IsPersonsFolder);
    }
}
