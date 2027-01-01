using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// <summary>The same settings on several PCs. Temporary folders stand for the PCs and for the folder between them, and each PC has its own clock.</summary>
public sealed partial class SyncTests : IDisposable
{
    private static readonly string[] Usual = [.. SyncGroups.All.Where(g => g.IsUsual).Select(g => g.Key)];
    private static readonly string Other = new('b', 32);
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly DateTimeOffset start = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
    private readonly string cloud;
    private readonly PC a, b;

    public SyncTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        cloud = Directory.CreateDirectory(Path.Combine(root, "cloud")).FullName;
        (a, b) = (new(this, "a"), new(this, "b"));
    }
    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Files => Path.Combine(cloud, SyncFiles.FolderName);
    private string[] All => Directory.Exists(Files) ? Directory.GetFiles(Files) : [];
    private void Put(string id, string text) { Directory.CreateDirectory(Files); File.WriteAllText(Path.Combine(Files, $"pc-{id}.json"), text); }
    private long At(double hours) => start.AddHours(hours).ToUnixTimeMilliseconds();
    private string Written(string property, JsonNode? value, long? at = null, string? by = null, int version = SyncFiles.Version, string format = SyncFiles.Format) => new JsonObject
    {
        ["format"] = format, ["version"] = version, ["mark"] = new string('c', 32),
        ["settings"] = new JsonObject { [property] = new JsonObject { ["value"] = value, ["at"] = at ?? At(-1), ["by"] = by ?? Other, ["over"] = new JsonObject() } },
    }.ToJsonString();

    /// One computer: OmniGraft's folder, the settings in use and a clock.
    private sealed class PC
    {
        public readonly string Root;
        public readonly SyncFiles Files;
        public readonly Slips Slips;
        public Settings Settings = new();
        /// settings.json. What is only in Settings is lost at a restart.
        public string Disk { get => System.IO.File.Exists(Settings.PathIn(Place)) ? System.IO.File.ReadAllText(Settings.PathIn(Place)) : "{}"; set => System.IO.File.WriteAllText(Settings.PathIn(Place), value); }
        public readonly string Place;
        public DateTimeOffset Now;
        public bool HasDialog, HasTyped, SavesNothing;
        public string Waits = "";
        public readonly List<string> Told = [];
        public int Taken;
        public SyncModel Its;

        public PC(SyncTests test, string name)
        {
            (Root, Now) = (Directory.CreateDirectory(Path.Combine(test.root, name)).FullName, test.start);
            Place = Directory.CreateDirectory(Path.Combine(test.root, name + " own")).FullName;
            Disk = new Settings().ToJson().ToJsonString();
            Files = new(new AccountStore(Root));
            Slips = new(Files);
            Its = Start();
        }
        public SyncModel Start()
        {
            // As MainModel does it: all or nothing.
            Its = new(Slips, () => Settings, (from, which) =>
            {
                if (SavesNothing) return false;
                foreach (var its in SettingsBackup.All.Where(k => which.Contains(k.Property))) its.Its.SetValue(Settings, its.Its.GetValue(from));
                Settings.Save(Place);
                Taken++;
                return true;
            }, () => Waits.Length > 0 ? Waits : Settings.AreNotOwn ? "Waits, as the settings couldn’t be read." : "", () => HasDialog, () => HasTyped, () => Now, CancellationToken.None);
            Its.Told += Told.Add;
            Its.Begin();
            return Its;
        }
        /// As a choice in the window, without a look into the folder.
        public void Choose(Action<Settings> change) { change(Settings); Its.Made(); if (!SavesNothing) Settings.Save(Place); }
        /// OmniGraft ends and starts again with what is on the disk.
        public void Restart() { Settings = Settings.From(JsonNode.Parse(Disk)!.AsObject()); Start(); }
        /// Another program holds settings.json while OmniGraft starts, or it is damaged or gone.
        public void RestartWithout(string what)
        {
            if (what == "damaged") Disk = "{";
            if (what == "missing") System.IO.File.Delete(Settings.PathIn(Place));
            Settings = what == "missing" ? new() : Settings.Unread(Place, isDamaged: what == "damaged");
            Start();
        }
        /// As the omnigraft command does it while no window runs.
        public void Command(string property, JsonNode value)
        {
            var own = JsonNode.Parse(Disk)!.AsObject();
            var made = own["MadeByCommand"] as JsonObject ?? [];
            (own[property], made[property]) = (value, Now.ToUnixTimeMilliseconds());
            own["MadeByCommand"] = made.DeepClone();
            Disk = own.ToJsonString();
            Restart();
        }
        public async Task Set(Action<Settings> change) { Choose(change); Now = Now.AddMinutes(1); await Its.LookAsync(); }
        public string File => SyncFiles.FileIn(Its.Folder, Files.Load().Id);
    }

    /// The note and the folder, which fail when they are told to.
    private sealed class Slips(ISettingsSync its) : ISettingsSync
    {
        public bool SavesNoNote, WritesNothing;
        public Action? Writing, Written;
        public SyncState Load() => its.Load();
        public void Save(SyncState state) { if (SavesNoNote) throw new IOException("full"); its.Save(state); }
        public string? Refuses(string folder) => its.Refuses(folder);
        public SyncRead Read(string folder, string own) => its.Read(folder, own);
        public void Write(string folder, SyncFile file) { Writing?.Invoke(); if (WritesNothing) throw new IOException("held"); its.Write(folder, file); Written?.Invoke(); }
        public void Remove(string folder, SyncState state) => its.Remove(folder, state);
    }

    private async Task Both(string[]? groups = null)
    {
        await a.Its.TurnOnAsync(cloud, groups ?? Usual);
        await b.Its.TurnOnAsync(cloud, groups ?? Usual);
        await Round();
    }
    private async Task Round() { foreach (var pc in new[] { a, b, a, b }) { pc.Now = pc.Now.AddMinutes(1); await pc.Its.LookAsync(); } }

    /// The settings are written into the chosen folder, so never into one of an account, whatever it is called on the way there.
    [Fact]
    public void A_folder_that_the_person_made_for_an_account_is_refused_through_a_link_too()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "person", "kimi")).FullName;
        System.IO.File.WriteAllText(Path.Combine(folder, "tui.toml"), "");
        var store = new AccountStore(a.Root);
        var its = store.UseFolder(Provider.Kimi, "side", folder);
        var (link, around) = (Path.Combine(root, "link"), Path.Combine(root, "around"));
        Core.Files.CreateJunction(link, folder);
        Core.Files.CreateJunction(around, Path.Combine(root, "person"));
        foreach (var name in new[] { folder, link, Path.Combine(around, "kimi") }) Assert.Contains("one of your accounts", a.Files.Refuses(name));
        Assert.Null(a.Files.Refuses(Path.Combine(root, "person")));
        Assert.Equal([Path.Combine(its.HomeDir!, "tui.toml")], Directory.GetFileSystemEntries(its.HomeDir!));
        foreach (var name in new[] { link, around }) Directory.Delete(name);
    }

    [Fact]
    public async Task The_folder_in_which_the_settings_are_kept_is_no_folder_for_an_account()
    {
        System.IO.File.WriteAllText(Path.Combine(cloud, "tui.toml"), "");
        var store = new AccountStore(a.Root);
        store.LookAtFolder(Provider.Kimi, cloud);
        await a.Its.TurnOnAsync(cloud, Usual);
        Assert.Contains("several PCs", Assert.Throws<GraftException>(() => store.LookAtFolder(Provider.Kimi, cloud)).Message);
    }

    // What may go along

    [Fact]
    public void Only_listed_choices_go_along_and_none_of_them_belongs_to_a_program_a_file_an_account_or_safety()
    {
        var all = SyncGroups.All.SelectMany(g => g.Properties).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, p => Assert.Contains(SettingsBackup.All, k => k.Property == p && k.Travels));
        string[] never =
        [
            "RunsCommand", "CommandProgram", "CommandArguments", "LimitSoundFile", "SendsMessages", "MessagesAgents", "MessageService", "MessageServer", "MessageChat", "MessageSecret", "ProxyUse", "ProxyAddress", "ProxyExcept", "ProxyUser", "ProxyPassword", "OpenOn", "MiniScreen", "MiniPlace", "WindowPlace", "PagePlaces",
            "HideNames", "HideEmails", "HideDetails", "Offline", "ShowFaults", "CheckForUpdates", "UpdatesEvery", "DownloadUpdates", "InstallUpdates", "TestVersions", "ReopenAfterUpdate", "ReopenAfterRestart", "NameWindows", "UpdateClaudeQuietly",
            "TrayShows", "TrayAccounts", "TrayLimit", "MiniLimits", "OwnLevels", "OwnPaces", "ShowConversations", "KeepOldChats", "KeepHistory", "KeepNotices", "LogDetail", "BackUpDaily", "Dictation",
            "WarnOfSecrets", "WarnOfRunaways", "WarnOfCost", "WarnOfWords", "HoldAgentsBelow", "AlertWhenAgentWaits", "AlertWhenAgentIsDone", "AgentSound", "MarkAgents", "NameOnScreen", "NameInFront", "AwakeForAgents", "OpenKey", "UsageKey", "LowResources", "NoGraphicsCard",
            "ControlByPrograms", "ChangesByPrograms", "MemoryForPrograms", "PhonePage",
            // Nobody can choose one yet. It is decided with the first language, and SettingTable has to have it for that.
            "Language",
        ];
        Assert.Empty(all.Intersect(never));
        Assert.All(never, p => Assert.NotNull(typeof(Settings).GetProperty(p)));
        // A new choice has to be put on one of the two sides by a person.
        Assert.Empty(SettingsBackup.All.Select(k => k.Property).Except(all).Except(never).Except(["GroupChats"]));
        // Every one there is, so that a new one can't be forgotten in the list of a backup either.
        Assert.Equal(typeof(Settings).GetProperties().Where(p => p.CanWrite).Select(p => p.Name).Order(), all.Concat(never.Except(SettingsBackup.Notes)).Append("GroupChats").Concat(SettingsBackup.Notes).Order());
    }

    [Fact]
    public void Each_of_them_can_come_by_itself()
    {
        foreach (var its in SettingTable.All.Where(s => SyncGroups.Has(s.Property)))
            // A picture is a file of the PC it was chosen on.
            foreach (var value in its.Values.Where(v => its.Property != "WindowBack" || v.Word != "picture"))
                Assert.True(SyncGroups.With(new(), its.Property, value.Node!) is { } next && JsonNode.DeepEquals(SyncGroups.Values(next)[its.Property], value.Node), $"{its.Property} {value.Json}");
        Assert.Equal(["Usage"], SyncGroups.With(new(), "HiddenPages", new JsonArray("Usage"))!.HiddenPages);
        Assert.Equal([Provider.Grok], SyncGroups.With(new(), "MutedApps", new JsonArray("Grok"))!.MutedApps);
    }

    [Fact]
    public async Task Nothing_is_written_or_read_before_it_is_turned_on()
    {
        a.Settings.Theme = Theme.Dark;
        await a.Its.LookAsync();
        var look = await a.Its.LookAtAsync(cloud, Usual);
        Assert.Equal(("", 0), (look.Problem, look.Others));
        Assert.Equal(["Theme"], look.Sent);
        Assert.False(a.Its.IsOn);
        Assert.Empty(Directory.GetFileSystemEntries(cloud));
        Assert.Empty(Directory.GetFileSystemEntries(a.Root));
    }

    [Fact]
    public async Task The_file_has_only_what_was_chosen_and_nothing_of_this_PC()
    {
        (a.Settings.Theme, a.Settings.Zoom, a.Settings.CommandProgram, a.Settings.RunsCommand, a.Settings.HideNames, a.Settings.ProxyAddress) = (Theme.Dark, 125, @"C:\tool.exe", true, true, "http://proxy.example.com:8080");
        a.Settings.TrayAccounts = ["claude/work"];
        await a.Its.TurnOnAsync(cloud, Usual);
        var text = File.ReadAllText(Assert.Single(All));
        Assert.Contains("Dark", text);
        Assert.All(new[] { "Zoom", "tool.exe", "RunsCommand", "Hide", "proxy", "work", root.Replace(@"\", @"\\"), Environment.MachineName, Environment.UserName }, t => Assert.DoesNotContain(t, text, StringComparison.OrdinalIgnoreCase));
        Assert.Matches(@"^pc-[0-9a-f]{32}\.json$", Path.GetFileName(All[0]));
    }

    // Two PCs

    [Fact]
    public async Task Two_PCs_that_changed_different_settings_keep_both()
    {
        await Both();
        a.Settings.Theme = Theme.Dark;
        b.Settings.Rings = !b.Settings.Rings;
        var rings = b.Settings.Rings;
        await Round();
        Assert.All(new[] { a, b }, pc => Assert.Equal((Theme.Dark, rings), (pc.Settings.Theme, pc.Settings.Rings)));
        Assert.Empty(a.Told.Concat(b.Told));
        Assert.Equal(("Rings", false), Assert.Single(a.Its.Back()) is var back ? (back.Property, back.Both) : default);
    }

    [Fact]
    public async Task The_later_change_of_the_same_setting_counts_and_the_other_PC_is_told_with_a_way_back()
    {
        await Both();
        await a.Set(s => s.AlertBelow = 20);
        b.Settings.AlertBelow = 5;
        b.Now = a.Now.AddMinutes(10);
        await Round();
        Assert.Equal((5, 5), (a.Settings.AlertBelow, b.Settings.AlertBelow));
        Assert.Contains("Tell me when a limit is low", Assert.Single(a.Told));
        Assert.Empty(b.Told);
        Assert.True(Assert.Single(a.Its.Back()).Both);

        await a.Its.PutBackAsync(["AlertBelow"]);
        await Round();
        Assert.Equal((20, 20), (a.Settings.AlertBelow, b.Settings.AlertBelow));
        Assert.False(a.Its.HasBack);
        // For the other PC it is a change like any other: not one that nobody knew of.
        Assert.Single(a.Told);
        Assert.Empty(b.Told);
    }

    [Fact]
    public async Task Once_they_agree_nothing_is_written_any_more()
    {
        a.Settings.Theme = Theme.Dark;
        b.Settings.Theme = Theme.Light;
        // Only a newer version knows this one.
        Put(Other, Written("PanelSize", "Enormous"));
        await Both();
        await Round();
        Assert.Equal(a.Settings.Theme, b.Settings.Theme);
        var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
        var taken = a.Taken + b.Taken;
        await Round();
        Assert.Equal(before, Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText));
        Assert.Equal(taken, a.Taken + b.Taken);
    }

    [Theory]
    [InlineData(-24)]
    [InlineData(24)]
    [InlineData(47)]
    public async Task A_change_made_after_seeing_another_counts_whatever_the_clocks_say(int hours)
    {
        b.Now = b.Now.AddHours(hours);
        await Both();
        foreach (var (pc, below) in new[] { (a, 20), (b, 5), (a, 10), (b, 20) })
        {
            await pc.Set(s => s.AlertBelow = below);
            await Round();
            Assert.Equal((below, below), (a.Settings.AlertBelow, b.Settings.AlertBelow));
        }
        Assert.Empty(a.Told.Concat(b.Told));
    }

    [Fact]
    public async Task Two_PCs_that_start_at_once_come_to_the_same()
    {
        (a.Settings.Theme, a.Settings.Rings) = (Theme.Dark, true);
        (b.Settings.Theme, b.Settings.AlertBelow) = (Theme.Light, 20);
        await Task.WhenAll(a.Its.TurnOnAsync(cloud, Usual), b.Its.TurnOnAsync(cloud, Usual));
        await Round();
        Assert.Equal(SyncGroups.Values(a.Settings).Select(v => v.ToString()), SyncGroups.Values(b.Settings).Select(v => v.ToString()));
        Assert.Equal((true, 20), (a.Settings.Rings, a.Settings.AlertBelow));
        Assert.Equal(2, All.Length);
    }

    [Fact]
    public async Task Whoever_joins_sees_first_what_changes_and_original_choices_never_replace_chosen_ones()
    {
        (a.Settings.Theme, a.Settings.AlertBelow) = (Theme.Dark, 20);
        await a.Its.TurnOnAsync(cloud, Usual);
        (b.Settings.Theme, b.Settings.Rings) = (Theme.Light, true);
        b.Now = b.Now.AddHours(1);
        var look = await b.Its.LookAtAsync(cloud, Usual);
        Assert.Equal(["Theme", "Tell me when a limit is low"], look.Changes.Select(c => c.Name));
        Assert.Equal(1, look.Others);
        Assert.Equal(Theme.Light, b.Settings.Theme);
        await b.Its.TurnOnAsync(cloud, Usual);
        await Round();
        Assert.All(new[] { a, b }, pc => Assert.Equal((Theme.Dark, 20, true), (pc.Settings.Theme, pc.Settings.AlertBelow, pc.Settings.Rings)));
        await b.Its.PutBackAsync(["Theme"]);
        await Round();
        Assert.Equal(Theme.Light, a.Settings.Theme);
    }

    [Fact]
    public async Task A_group_that_is_added_later_takes_what_the_others_have()
    {
        await a.Its.TurnOnAsync(cloud, ["look", "pc"]);
        await a.Set(s => s.Zoom = 125);
        await b.Its.TurnOnAsync(cloud, ["look"]);
        b.Settings.Zoom = 150;
        await Round();
        Assert.Equal((125, 150), (a.Settings.Zoom, b.Settings.Zoom));
        // While the folder is away nobody knows what they have, so nothing is said.
        Directory.Move(cloud, cloud + "2");
        await b.Its.TurnOnAsync(cloud, ["look", "pc"]);
        Directory.Move(cloud + "2", cloud);
        await Round();
        Assert.Equal((125, 125), (a.Settings.Zoom, b.Settings.Zoom));
        // And one that is left out goes from this PC's file.
        await b.Its.TurnOnAsync(cloud, ["look"]);
        Assert.DoesNotContain("Zoom", File.ReadAllText(b.File));
    }

    // Trouble

    [Fact]
    public async Task What_a_newer_version_wrote_is_left_alone()
    {
        Put(Other, Written("PanelSize", "Enormous"));
        await Both();
        await a.Set(s => s.Rings = !s.Rings);
        Assert.Equal(PanelSize.Roomy, a.Settings.PanelSize);
        Assert.DoesNotContain("PanelSize", File.ReadAllText(a.File));
        // One that a person chooses here since counts.
        await a.Set(s => s.PanelSize = PanelSize.Compact);
        await Round();
        Assert.Equal(PanelSize.Compact, b.Settings.PanelSize);

        // This PC had a newer version itself.
        var mine = JsonNode.Parse(File.ReadAllText(a.File))!;
        mine["settings"]!["Tomorrow"] = new JsonObject { ["value"] = 7, ["at"] = At(0), ["by"] = Other, ["over"] = new JsonObject() };
        File.WriteAllText(a.File, mine.ToJsonString());
        await a.Set(s => s.Rings = !s.Rings);
        Assert.Contains("Tomorrow", File.ReadAllText(a.File));

        Put(new('d', 32), Written("Theme", "Dark", version: 2));
        await a.Its.LookAsync();
        Assert.Equal(Theme.System, a.Settings.Theme);
        Assert.Contains("newer OmniGraft", a.Its.State);
    }

    [Fact]
    public async Task Nothing_that_could_do_harm_comes_from_the_folder()
    {
        await a.Its.TurnOnAsync(cloud, [.. SyncGroups.All.Select(g => g.Key)]);
        var before = a.Settings.ToJson().ToJsonString();
        foreach (var (property, value) in new (string, JsonNode?)[]
        {
            ("RunsCommand", true), ("CommandProgram", @"C:\evil.exe"), ("CommandArguments", "/x"), ("LimitSoundFile", @"\\evil\a.wav"), ("LimitSound", "own"), ("WindowBack", "Picture"), ("WindowBack", (int)WindowBack.Picture), ("HideNames", false), ("InstallUpdates", true),
            ("ProxyAddress", "http://evil.example:1"), ("Offline", false), ("ShowConversations", true), ("WarnOfSecrets", false), ("Theme", 7), ("Theme", null), ("Zoom", "125"), ("Zoom", 100000), ("OwnPage", "red;"), ("MutedApps", "Claude"),
            ("HiddenPages", new JsonArray(new JsonObject())), ("PageOrder", new JsonArray(new string('x', 5000))), ("AlertBelow", 3), ("Keys", new JsonArray(1)), ("../../x", "y"),
        })
        {
            Put(Other, Written(property, value));
            await a.Its.LookAsync();
            Assert.True(before == a.Settings.ToJson().ToJsonString(), property);
        }
    }

    public static TheoryData<string> Wrong => new()
    {
        "", "{", "[]", "null", "\"\"", "{}", "\0\0\0\0", """{"format":"omnigraft-settings","version":1,"mark":""", """{"format":"omnigraft-settings","version":"1","mark":"","settings":{}}""",
        """{"format":"other","version":1,"mark":"cccccccccccccccccccccccccccccccc","settings":{}}""", """{"format":"omnigraft-settings","version":1,"mark":"cccccccccccccccccccccccccccccccc","settings":[]}""",
        "LONG", "DEEP",
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public async Task A_damaged_file_or_half_of_one_changes_nothing_until_it_is_whole(string text)
    {
        text = text switch { "LONG" => Written("Theme", "Dark") + new string(' ', SyncFiles.Longest), "DEEP" => string.Concat(Enumerable.Repeat("{\"a\":", 2000)), _ => text };
        await a.Its.TurnOnAsync(cloud, Usual);
        Put(Other, text);
        await a.Set(s => s.Rings = !s.Rings);
        Assert.Equal(Theme.System, a.Settings.Theme);
        Assert.Contains("damaged or not whole yet", a.Its.State);
        Assert.Equal(text, File.ReadAllText(Path.Combine(Files, $"pc-{Other}.json")));
        Put(Other, Written("Theme", "Dark"));
        await a.Its.LookAsync();
        Assert.Equal(Theme.Dark, a.Settings.Theme);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(long.MaxValue)]
    public async Task A_time_that_nobody_has_counts_as_none(long at)
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        Put(Other, Written("Theme", "Dark", at));
        await a.Its.LookAsync();
        Assert.Equal(Theme.System, a.Settings.Theme);
    }

    [Fact]
    public async Task Copies_that_a_cloud_program_makes_are_nobodys()
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        foreach (var name in new[] { $"pc-{Other} (1).json", $"pc-{Other}-DESKTOP.json", $"pc-{Other} (conflicted copy).json", $"pc-{Other}.json.tmp", "settings (conflict).json", "desktop.ini" }) File.WriteAllText(Path.Combine(Files, name), Written("Theme", "Dark"));
        await a.Its.LookAsync();
        Assert.Equal(Theme.System, a.Settings.Theme);
        Assert.Contains("No other PC", a.Its.State);
        Assert.Equal(7, All.Length);
    }

    [Fact]
    public async Task A_file_that_cannot_be_opened_yet_is_waited_for()
    {
        a.Settings.Theme = Theme.Light;
        Put(Other, Written("Theme", "Dark"));
        using (new FileStream(Path.Combine(Files, $"pc-{Other}.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Contains("isn’t on this PC yet", (await a.Its.LookAtAsync(cloud, Usual)).Problem);
            await a.Its.TurnOnAsync(cloud, Usual);
            Assert.Contains("can’t be opened yet", a.Its.State);
            // What this PC has could take the place of what isn't known yet.
            Assert.Single(All);
        }
        await a.Its.LookAsync();
        Assert.Equal((Theme.Dark, 2), (a.Settings.Theme, All.Length));
    }

    [Fact]
    public async Task A_missing_folder_isnt_made_and_changes_go_along_once_it_is_back()
    {
        await Both();
        Directory.Move(cloud, cloud + "2");
        await a.Set(s => s.Theme = Theme.Dark);
        Assert.False(Directory.Exists(cloud));
        Assert.Contains("can’t be opened now", a.Its.State);
        // Made later than the change of the first PC, though that one gets there later.
        b.Now = a.Now.AddHours(1);
        b.Settings.Theme = Theme.Light;
        await b.Its.LookAsync();
        Directory.Move(cloud + "2", cloud);
        a.Now = b.Now.AddHours(1);
        await Round();
        Assert.Equal((Theme.Light, Theme.Light), (a.Settings.Theme, b.Settings.Theme));
        Assert.Contains("can’t be opened", (await a.Its.LookAtAsync(Path.Combine(root, "nowhere"), Usual)).Problem);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_written_to_still_brings_the_changes_of_others()
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        File.SetAttributes(a.File, FileAttributes.ReadOnly);
        try
        {
            Put(Other, Written("Theme", "Dark"));
            await a.Set(s => s.Rings = !s.Rings);
            Assert.Equal(Theme.Dark, a.Settings.Theme);
            Assert.Contains("can’t be saved in the folder", a.Its.State);
        }
        finally { File.SetAttributes(a.File, FileAttributes.Normal); }
        await a.Its.LookAsync();
        Assert.DoesNotContain("can’t be saved in the folder", a.Its.State);
        Assert.Contains("Rings", File.ReadAllText(a.File));
    }

    [Fact]
    public async Task Settings_that_were_reset_stay_on_this_PC_and_those_that_were_lost_come_back()
    {
        await Both();
        await a.Set(s => (s.Theme, s.Rings, s.AlertBelow) = (Theme.Dark, true, 20));
        await Round();
        // The file is gone, which nobody chose.
        b.Disk = new Settings().ToJson().ToJsonString();
        b.Restart();
        await b.Its.LookAsync();
        await Round();
        Assert.All(new[] { a, b }, pc => Assert.Equal((true, Theme.Dark, true, 20), (pc.Its.IsOn, pc.Settings.Theme, pc.Settings.Rings, pc.Settings.AlertBelow)));

        // Backups does this before it saves the others.
        b.Files.Stop();
        b.Disk = new Settings().ToJson().ToJsonString();
        b.Restart();
        await b.Its.LookAsync();
        await Round();
        Assert.False(b.Its.IsOn);
        Assert.Contains("reset or restored", b.Its.Ended);
        Assert.Equal((Theme.Dark, true, 20), (a.Settings.Theme, a.Settings.Rings, a.Settings.AlertBelow));
        Assert.Equal(Theme.System, b.Settings.Theme);
        // And they can be had back.
        await b.Its.TurnOnAsync(cloud, Usual);
        Assert.Equal((Theme.Dark, true, 20), (b.Settings.Theme, b.Settings.Rings, b.Settings.AlertBelow));
    }

    [Fact]
    public async Task Putting_several_original_choices_back_is_no_reset()
    {
        await Both();
        await a.Set(s => (s.Theme, s.Rings, s.AlertBelow) = (Theme.Dark, true, 20));
        await Round();
        await b.Its.PutBackAsync(["Theme", "Rings", "AlertBelow"]);
        await Round();
        Assert.True(b.Its.IsOn);
        Assert.Equal((Theme.System, new Settings().Rings, new Settings().AlertBelow), (a.Settings.Theme, a.Settings.Rings, a.Settings.AlertBelow));
    }

    [Fact]
    public async Task Nothing_happens_while_the_settings_are_not_the_persons_or_a_backup_is_at_work()
    {
        await Both();
        var before = File.ReadAllText(b.File);
        await a.Set(s => s.Theme = Theme.Dark);
        b.Waits = "Waits.";
        await b.Set(s => s.Rings = !s.Rings);
        Assert.Equal((before, Theme.System, "Waits."), (File.ReadAllText(b.File), b.Settings.Theme, b.Its.State));
    }

    [Theory]
    [InlineData(true, "until the open dialog is closed")]
    [InlineData(false, "until what you typed in OmniGraft is saved or cleared")]
    public async Task Under_an_open_dialog_or_typed_text_nothing_changes_but_this_PCs_changes_go_along(bool isDialog, string why)
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        (b.HasDialog, b.HasTyped) = (isDialog, !isDialog);
        await b.Set(s => s.Rings = !s.Rings);
        Assert.Equal(Theme.System, b.Settings.Theme);
        Assert.Contains(why, b.Its.State);
        Assert.Contains("Rings", File.ReadAllText(b.File));
        (b.HasDialog, b.HasTyped) = (false, false);
        await b.Its.LookAsync();
        Assert.Equal(Theme.Dark, b.Settings.Theme);
    }

    [Fact]
    public async Task A_copy_of_OmniGrafts_folder_on_another_PC_becomes_a_PC_of_its_own()
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        File.Copy(Path.Combine(a.Root, SyncFiles.OwnName), Path.Combine(b.Root, SyncFiles.OwnName));
        b.Settings = Settings.From(a.Settings.ToJson());
        b.Start();
        await a.Set(s => s.Theme = Theme.Dark);
        await b.Set(s => s.Rings = !s.Rings);
        await Round();
        Assert.Equal(2, All.Length);
        Assert.Equal((Theme.Dark, a.Settings.Rings), (b.Settings.Theme, b.Settings.Rings));
    }

    [Fact]
    public async Task What_is_known_is_kept_for_the_next_start()
    {
        await Both();
        await a.Set(s => s.AlertBelow = 20);
        await Round();
        b.Start();
        await b.Its.ComeAsync();
        Assert.True(b.Its.IsOn);
        Assert.Equal(cloud, b.Its.Folder);
        Assert.Equal("AlertBelow", Assert.Single(b.Its.Back()).Property);
        for (var day = 0; day < 30; day++) { b.Now = b.Now.AddDays(1); await b.Its.LookAsync(); }
        Assert.True(b.Its.HasBack);
        b.Now = b.Now.AddDays(1);
        await b.Its.LookAsync();
        Assert.False(b.Its.HasBack);

        File.WriteAllText(Path.Combine(b.Root, SyncFiles.OwnName), "{\"On\":true,");
        b.Start();
        await b.Its.LookAsync();
        Assert.False(b.Its.IsOn);
        Assert.Contains("damaged", b.Its.Ended);
    }

    [Fact]
    public async Task A_sound_of_ones_own_is_neither_sent_nor_replaced()
    {
        await Both();
        (b.Settings.LimitSound, b.Settings.LimitSoundFile) = (WindowsSounds.Own, @"C:\mine.wav");
        await b.Its.LookAsync();
        await a.Set(s => s.LimitSound = Settings.Silent);
        await Round();
        Assert.Equal(WindowsSounds.Own, b.Settings.LimitSound);
        Assert.DoesNotContain("mine.wav", string.Concat(All.Select(File.ReadAllText)));
    }

    // Turning it off

    [Fact]
    public async Task Turning_it_off_leaves_the_settings_and_offers_to_remove_the_file()
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        await Round();
        b.Its.TurnOff();
        Assert.Equal((false, true, Theme.Dark), (b.Its.IsOn, b.Its.CanRemove, b.Settings.Theme));
        await a.Set(s => s.Theme = Theme.Light);
        await b.Its.LookAsync();
        Assert.Equal((Theme.Dark, 2), (b.Settings.Theme, All.Length));

        File.WriteAllText(Path.Combine(Files, "mine.txt"), "x");
        await b.Its.RemoveAsync();
        Assert.False(b.Its.CanRemove);
        Assert.Equal(new[] { a.File, Path.Combine(Files, "mine.txt") }.Order(), All.Order());
        a.Its.TurnOff();
        await a.Its.RemoveAsync();
        Assert.True(Directory.Exists(Files));
        Assert.True(Directory.Exists(cloud));
    }

    [Fact]
    public async Task The_last_file_takes_the_empty_folder_along_but_never_the_chosen_one()
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        a.Its.TurnOff();
        await a.Its.RemoveAsync();
        Assert.Empty(Directory.GetFileSystemEntries(cloud));
        // Whoever chooses the folder inside means the same one.
        var inside = Directory.CreateDirectory(Files).FullName;
        await a.Its.TurnOnAsync(inside, Usual);
        Assert.Single(All);
        a.Its.TurnOff();
        await a.Its.RemoveAsync();
        Assert.Empty(All);
        Assert.True(Directory.Exists(inside));
    }

    /// A power cut while the file is written leaves one with another name behind.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_power_cut_left_goes_with_the_file_and_that_of_other_PCs_stays(bool isFileThere)
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        string Left(string file) { var its = $"{file}.{Guid.NewGuid():N}.tmp"; File.WriteAllText(its, "{"); return its; }
        var (own, others, similar) = (Left(a.File), Left(Path.Combine(Files, $"pc-{Guid.NewGuid():N}.json")), a.File + ".old.tmp");
        File.WriteAllText(similar, "mine");
        if (!isFileThere) File.Delete(a.File);
        a.Its.TurnOff();
        await a.Its.RemoveAsync();
        Assert.False(File.Exists(own));
        Assert.Equal(new[] { others, similar }.Order(), All.Order());
        foreach (var file in All) File.Delete(file);
        // Without those the folder goes too.
        await a.Its.TurnOnAsync(cloud, Usual);
        Left(a.File);
        a.Its.TurnOff();
        await a.Its.RemoveAsync();
        Assert.False(Directory.Exists(Files));
    }

    /// One of today can be of a PC with a copy of this folder, which writes at this moment.
    [Fact]
    public async Task What_a_power_cut_left_goes_with_the_next_writing_once_it_is_a_day_old()
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        var (old, fresh, others) = ($"{a.File}.{Guid.NewGuid():N}.tmp", $"{a.File}.{Guid.NewGuid():N}.tmp", Path.Combine(Files, $"pc-{Guid.NewGuid():N}.json.{Guid.NewGuid():N}.tmp"));
        foreach (var file in new[] { old, fresh, others }) File.WriteAllText(file, "{");
        foreach (var file in new[] { old, others }) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-2));
        await a.Set(s => s.Theme = Theme.Dark);
        Assert.Equal(new[] { a.File, fresh, others }.Order(), All.Order());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_file_that_is_being_written_when_it_is_removed_does_not_come_back(bool fails, bool isOnAgain)
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        using ManualResetEventSlim began = new(), goesOn = new();
        // A cloud program can hold it up for long.
        a.Slips.Writing = () => { began.Set(); goesOn.Wait(TimeSpan.FromSeconds(20)); };
        a.Choose(s => s.Theme = Theme.Dark);
        a.Now = a.Now.AddMinutes(1);
        var look = a.Its.LookAsync();
        Assert.True(await Task.Run(() => began.Wait(TimeSpan.FromSeconds(20))));
        a.Its.TurnOff();
        var removing = a.Its.RemoveAsync();
        var again = isOnAgain ? a.Its.TurnOnAsync(cloud, Usual) : Task.CompletedTask;
        await Task.Delay(500);
        Assert.False(removing.IsCompleted);
        (a.Slips.Writing, a.Slips.WritesNothing) = (null, fails);
        goesOn.Set();
        await Task.WhenAll(look, removing, again);
        Assert.Equal((!isOnAgain, isOnAgain, isOnAgain ? 1 : 0), (!a.Its.IsOn, a.Its.CanRemove || a.Its.IsOn, All.Length));
        if (isOnAgain) Assert.Contains("Dark", File.ReadAllText(a.File));
        else Assert.StartsWith("This PC’s file is gone", a.Its.Ended);
    }

    [Fact]
    public async Task A_file_that_another_PC_writes_under_the_same_name_is_not_removed()
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        File.WriteAllText(a.File, Written("Theme", "Dark"));
        a.Its.TurnOff();
        await a.Its.RemoveAsync();
        Assert.Single(All);
        Assert.NotEqual("", a.Its.Ended);
    }

    [Fact]
    public async Task A_folder_of_OmniGraft_or_of_an_account_is_refused()
    {
        var store = new AccountStore(a.Root);
        store.Add(Provider.Claude, "work");
        var account = store.Saved().Single();
        foreach (var folder in new[] { a.Root, Path.Combine(a.Root, "x"), account.DataDir!, account.HomeDir!, "relative", "" })
            Assert.True((await a.Its.LookAtAsync(folder, Usual)).Problem.Length > 0, folder);
        Assert.Equal("", (await a.Its.LookAtAsync(cloud, Usual)).Problem);
    }

    [Fact]
    public async Task Changes_that_could_not_be_saved_are_not_taken_for_the_persons_own()
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        b.SavesNothing = true;
        await b.Its.LookAsync();
        Assert.Contains("couldn’t be saved", b.Its.State);
        b.SavesNothing = false;
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
        Assert.Empty(a.Told.Concat(b.Told));
    }
}
