using System.Security.Principal;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// "omnigraft settings", with and without a window that runs.
public sealed class SettingsCommandTests : IDisposable
{
    private const string Own = """{ "Theme": "Dark", "RefreshEvery": 30, "CommandProgram": "C:\\mine.exe", "FromLater": { "a": [ 1, 2 ] } }""";
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private string Place => Path.Combine(root, "settings.json");
    private JsonObject Saved => JsonNode.Parse(File.ReadAllText(Place))!.AsObject();

    public SettingsCommandTests() { File.WriteAllText(Place, Own); SettingsView.Patience = TimeSpan.FromSeconds(2); }
    public void Dispose() => Directory.Delete(root, true);

    private string Change(string name, string value, Func<string, bool>? confirm = null) => string.Join("\n", SettingsView.Change(root, name, value, "1.2.3", confirm ?? (_ => throw new InvalidOperationException("asked"))));

    [Fact]
    public void One_choice_is_changed_and_all_the_rest_of_the_file_stays()
    {
        Assert.Equal("Theme: dark -> light.", Change("theme", "LIGHT"));
        var expected = JsonNode.Parse(Own)!.AsObject();
        expected["Theme"] = "Light";
        Assert.True(JsonNode.DeepEquals(expected, Saved), Saved.ToJsonString());
        Assert.Equal("Theme: light, as before.", Change("theme", "light"));
    }

    [Fact]
    public void When_it_was_changed_is_noted_only_where_several_PCs_have_the_same_settings()
    {
        Change("theme", "light");
        Assert.Null(Saved["MadeByCommand"]);
        File.WriteAllText(Path.Combine(root, "sync.json"), "{}");
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Change("theme", "dark");
        Change("theme", "dark");
        Change("rings", "on");
        var made = Saved["MadeByCommand"]!.AsObject();
        Assert.Equal(["Theme", "Rings"], made.Select(m => m.Key));
        Assert.InRange(made["Theme"]!.GetValue<long>(), before, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    [Theory]
    [InlineData("theme", "pink", "'pink' isn't a choice for theme. Choices:  system (same as Windows), light, dark")]
    [InlineData("refresh", "7", "'7' isn't a choice for refresh.")]
    [InlineData("CommandProgram", "x", "There is no setting called 'CommandProgram'.")]
    [InlineData("NewsSeen", "x", "There is no setting called 'NewsSeen'.")]
    public void Only_what_the_window_offers_can_be_chosen(string name, string value, string says)
    {
        Assert.StartsWith(says, Assert.Throws<UsageError>(() => Change(name, value)).Message);
        Assert.Equal(Own, File.ReadAllText(Place));
    }

    [Theory]
    [InlineData("quiet-from", "21:30", "This needs quiet hours.")]
    [InlineData("proxy", "own", "Your own proxy has no address yet.")]
    [InlineData("refresh-open-often", "on", null)]
    [InlineData("quiet-hours", "on", null)]
    public void What_is_greyed_out_in_the_window_is_refused(string name, string value, string? says)
    {
        if (says is null) { Change(name, value); return; }
        Assert.StartsWith(says, Assert.Throws<GraftException>(() => Change(name, value)).Message);
        Assert.Equal(Own, File.ReadAllText(Place));
    }

    [Fact]
    public void A_risky_one_is_changed_only_after_a_yes()
    {
        var asked = "";
        Assert.Equal("Nothing was changed.", Change("install-updates", "on", about => { asked = about; return false; }));
        Assert.Contains("without asking", asked);
        // Also with its window open, which the person has to know before saying yes.
        Assert.Contains("closed or minimized for 5 minutes, or left out of sight behind other windows for an hour", asked);
        Assert.Equal(Own, File.ReadAllText(Place));
        Change("install-updates", "on", _ => true);
        Assert.True((bool)Saved["InstallUpdates"]!);
        // Back is no risk.
        Change("install-updates", "off");
    }

    [Fact]
    public void A_damaged_or_held_file_is_never_written()
    {
        File.WriteAllText(Place, "{ broken");
        Assert.Contains("damaged", Assert.Throws<GraftException>(() => Change("theme", "light")).Message);
        Assert.Equal("{ broken", File.ReadAllText(Place));
        File.WriteAllText(Place, Own);
        using (new FileStream(Place, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Contains("holds the settings file", Assert.Throws<GraftException>(() => Change("theme", "light")).Message);
        Assert.Equal(Own, File.ReadAllText(Place));
    }

    [Fact]
    public void The_first_choice_of_all_leaves_the_first_start_of_the_window_as_it_is()
    {
        File.Delete(Place);
        Change("theme", "dark");
        Assert.Equal(("1.2.3", true), ((string?)Saved["NewsSeen"], (bool)Saved["ShowsGuide"]!));
    }

    /// Holds the turn as the window does, on a thread of its own.
    private void WhileOpen(Action act)
    {
        using ManualResetEventSlim has = new(), ends = new();
        var window = new Thread(() =>
        {
            using var only = new Mutex(false, RunningApp.NameOf(root));
            only.WaitOne();
            has.Set();
            ends.Wait();
            only.ReleaseMutex();
        });
        window.Start();
        has.Wait();
        try { act(); }
        finally { ends.Set(); window.Join(); }
    }

    /// Long enough for a full PC, where a thread of the pool can come seconds later. The window hangs up on one that says nothing for 5 seconds, and so would on a test that waits for its thread.
    private static readonly TimeSpan Long = TimeSpan.FromMinutes(5);

    /// Listens as the window does.
    private Task Listen(Func<AppAsk, Task<AppAnswer>> answer, CancellationToken stop)
    {
        RunningApp.ToSend = SettingsView.ToAnswer = SettingsView.Patience = Long;
        return RunningApp.ListenAsync(root, answer, stop);
    }

    [Fact]
    public void An_open_window_changes_it_itself()
    {
        using var stop = new CancellationTokenSource();
        var asked = new List<AppAsk>();
        _ = Listen(ask =>
        {
            asked.Add(ask);
            if (ask.Value == "dark") return Task.FromResult(new AppAnswer(false, "Not now."));
            // As the window saves: all that it has.
            File.WriteAllText(Place, """{ "Theme": "Light", "Rings": true }""");
            return Task.FromResult(new AppAnswer(true, ""));
        }, stop.Token);
        WhileOpen(() =>
        {
            Assert.Equal("Theme: dark -> light. The open OmniGraft uses it at once.", Change("theme", "light"));
            Assert.Equal("""{ "Theme": "Light", "Rings": true }""", File.ReadAllText(Place));
            Assert.Equal("Not now.", Assert.Throws<GraftException>(() => Change("theme", "dark")).Message);
        });
        Assert.Equal([("set", "theme", "light"), ("set", "theme", "dark")], asked.Select(a => (a.Do, a.Name, a.Value)));
        stop.Cancel();
    }

    /// The turn of the app exists once for each session of Windows, so from another one it looks free. Nothing holds it here.
    [Fact]
    public void A_window_in_another_session_of_Windows_changes_it_itself()
    {
        using var stop = new CancellationTokenSource();
        var asked = 0;
        _ = Listen(_ => { asked++; return Task.FromResult(new AppAnswer(false, "By the window.")); }, stop.Token);
        // Also not between two that ask one after the other.
        for (var i = 1; i <= 20; i++)
        {
            Assert.Equal("By the window.", Assert.Throws<GraftException>(() => Change("theme", "light")).Message);
            Assert.Equal((i, Own), (asked, File.ReadAllText(Place)));
        }
        stop.Cancel();
    }

    [Fact]
    public void Nothing_is_sent_to_a_pipe_of_somebody_else()
    {
        using var stop = new CancellationTokenSource();
        var asked = 0;
        _ = Listen(_ => { asked++; return Task.FromResult(new AppAnswer(true, "")); }, stop.Token);
        AppAnswer? Ask(Func<SecurityIdentifier?, bool> isOurs) => RunningApp.Ask(root, new(AppAsk.Set, "theme", "light"), Long, Long, isOurs);
        SecurityIdentifier? owner = null;
        Assert.Contains("nothing was sent", Assert.Throws<GraftException>(() => Ask(its => { owner = its; return false; })).Message);
        Assert.NotNull(owner);
        Assert.Equal(0, asked);
        Assert.True(Ask(_ => true)!.Done);
        Assert.Equal(1, asked);
        stop.Cancel();
    }

    [Fact]
    public void An_elevated_terminal_knows_the_window_of_the_same_person()
    {
        SecurityIdentifier me = new("S-1-5-21-1-2-3-1001"), other = new("S-1-5-21-1-2-3-1002"), administrators = new("S-1-5-32-544");
        // What an elevated program makes belongs to the administrators.
        Assert.True(RunningApp.IsOurs(me, me, administrators));
        Assert.True(RunningApp.IsOurs(administrators, me, administrators));
        Assert.True(RunningApp.IsOurs(me, me, me));
        Assert.False(RunningApp.IsOurs(administrators, me, me));
        Assert.False(RunningApp.IsOurs(other, me, administrators));
        Assert.False(RunningApp.IsOurs(null, null, null));
    }

    [Fact]
    public void An_accent_colour_needs_the_original_scheme_as_in_the_window()
    {
        Change("colour-scheme", "sea");
        Assert.Contains("colour-scheme original", Assert.Throws<GraftException>(() => Change("accent", "teal")).Message);
        Change("colour-scheme", "original");
        Change("accent", "teal");
        Change("window-background", "see-through");
        var own = SettingsFile.Look(root);
        Assert.Equal(("original", "teal", "see-through"), (SettingTable.Find("colour-scheme")!.In(own).Word, SettingTable.Find("accent")!.In(own).Word, SettingTable.Find("window-background")!.In(own).Word));
    }

    [Fact]
    public void A_new_file_has_the_level_for_red_that_the_window_starts_with()
    {
        File.Delete(Place);
        Change("alert-below", "20");
        Assert.Equal("10", SettingTable.Find("red-below")!.In(SettingsFile.Look(root)).Word);
        // One of before 0.3.1 had one level for both, and this changes only the other.
        File.WriteAllText(Place, """{ "AlertBelow": 5 }""");
        Change("alert-below", "20");
        Assert.Equal("5", SettingTable.Find("red-below")!.In(SettingsFile.Look(root)).Word);
    }

    [Fact]
    public void The_notice_about_a_changed_percent_needs_the_history()
    {
        Change("history", "off");
        Assert.Contains("needs the history of limits", Assert.Throws<GraftException>(() => Change("alert-worth", "on")).Message);
        Change("history", "on");
        Change("alert-worth", "on");
        Assert.Equal("on", SettingTable.Find("alert-worth")!.In(SettingsFile.Look(root)).Word);
    }

    [Fact]
    public void A_lost_file_with_backups_is_left_to_the_window()
    {
        File.Delete(Place);
        // Without anything in it, there is nothing to go back to.
        var backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName;
        Change("theme", "light");
        File.Delete(Place);
        File.WriteAllText(Path.Combine(backups, "one.zip"), "");
        Assert.Contains("go back to a backup", Assert.Throws<GraftException>(() => Change("theme", "light")).Message);
        Assert.False(File.Exists(Place));
    }

    [Fact]
    public void Without_conversations_the_PC_isnt_kept_awake_for_them()
    {
        File.WriteAllText(Place, """{ "ShowConversations": true, "AwakeForAgents": true }""");
        Change("conversations", "off");
        Assert.Equal((false, false), ((bool)Saved["ShowConversations"]!, (bool)Saved["AwakeForAgents"]!));
        Change("conversations", "on");
        Assert.False((bool)Saved["AwakeForAgents"]!);
    }

    [Fact]
    public void A_window_that_says_nothing_costs_nothing()
    {
        WhileOpen(() => Assert.Contains("didn't answer, so nothing was changed", Assert.Throws<GraftException>(() => Change("theme", "light")).Message));
        Assert.Equal(Own, File.ReadAllText(Place));
    }

    [Fact]
    public void Everything_it_says_can_be_shown_by_an_old_console()
    {
        var own = SettingsFile.Look(root);
        var all = SettingsView.List(own).Concat(SettingTable.All.SelectMany(s => SettingsView.Show(own, s.Name))).ToList();
        Assert.All(all, line => Assert.DoesNotContain(line, c => c is < ' ' or > '~'));
        Assert.Contains(all, l => l.StartsWith("  refresh ") && l.Contains(" 30 ") && l.EndsWith("Refresh usage"));
        Assert.All(SettingsView.List(own).Where(l => l.StartsWith("  ")), l => Assert.InRange(l.Length, 1, 100));
        Assert.Equal(SettingTable.All.Count, SettingTable.All.Select(s => s.Name).Distinct().Count());
        Assert.All(SettingTable.All, s => { Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)*$", s.Name); Assert.NotNull(s.Find(s.Standard)); });
    }

    [Theory]
    [InlineData("1.0.0", false, "This is OmniGraft 1.0.0, the newest version.")]
    [InlineData("0.9.0", false, "This is OmniGraft 1.0.0, the newest version.")]
    [InlineData("1.0.1", false, "OmniGraft 1.0.1 is out. This is 1.0.0.")]
    [InlineData("1.0.1", true, "On its way.")]
    public async Task An_update_is_looked_for_and_installed_by_the_window(string newest, bool installs, string says)
    {
        AppAsk? asked = null;
        var said = await UpdateView.RunAsync(installs, "1.0.0", () => Task.FromResult<string?>(newest), _ => true, ask => { asked = ask; return new(true, "On its way."); });
        Assert.Equal(says, said[0]);
        Assert.Equal(installs ? "1.0.1" : null, asked?.Value);
        if (installs) Assert.Contains(Environment.ProcessId, asked!.Callers);
    }

    [Fact]
    public async Task An_update_needs_a_yes_an_answer_and_an_open_window()
    {
        Func<Task<string?>> newest = () => Task.FromResult<string?>("1.0.1");
        Assert.Equal(["Nothing was changed."], await UpdateView.RunAsync(true, "1.0.0", newest, _ => false, _ => throw new InvalidOperationException()));
        Assert.Contains("no answer", (await Assert.ThrowsAsync<GraftException>(() => UpdateView.RunAsync(true, "1.0.0", () => Task.FromResult<string?>(null), _ => true, _ => null))).Message);
        Assert.Contains("isn't open", (await Assert.ThrowsAsync<GraftException>(() => UpdateView.RunAsync(true, "1.0.0", newest, _ => true, ask => UpdateView.AskApp(root, ask)))).Message);
    }

    private const string Two = """[ { "tag_name": "v1.3.0", "prerelease": true, "assets": [ { "name": "releases.win.json" } ] }, { "tag_name": "v1.10.0", "assets": [] }, { "tag_name": "v1.2.0", "assets": [ { "name": "releases.win.json" }, { "name": "releases.win-arm64.json" } ] } ]""";

    [Theory]
    [InlineData(Two, "releases.win.json", "1.3.0")]
    // One without files for this processor can't be installed there.
    [InlineData(Two, "releases.win-arm64.json", "1.2.0")]
    [InlineData("[]", "releases.win.json", null)]
    [InlineData("""{ "message": "rate limit" }""", "releases.win.json", null)]
    [InlineData("<html>", "releases.win.json", null)]
    public void Test_versions_are_found_in_the_list_of_all_releases(string answer, string file, string? newest) => Assert.Equal(newest, Releases.NewestOfAll(answer, file));

    /// An urgent version can come out without the files for ARM.
    [Fact]
    public async Task A_release_without_files_for_this_processor_does_not_hide_the_one_before()
    {
        const string All = """[ { "tag_name": "v1.5.0", "prerelease": true, "assets": [ { "name": "releases.win-arm64.json" } ] }, { "tag_name": "v1.4.0", "prerelease": false, "assets": [ { "name": "releases.win.json" } ] }, { "tag_name": "v1.3.0", "prerelease": false, "assets": [ { "name": "releases.win-arm64.json" } ] } ]""";
        var asked = new List<string>();
        Task<string> Get(string address)
        {
            asked.Add(address);
            return address.EndsWith("releases.win.json") ? Task.FromResult("""{"Assets":[{"Version":"1.4.0"}]}""")
                : address.StartsWith("https://api.github.com/") ? Task.FromResult(All) : throw new HttpRequestException("Not Found", null, System.Net.HttpStatusCode.NotFound);
        }
        // Without the test version, which this person didn't choose.
        Assert.Equal("1.3.0", await Releases.NewestAsync(Get, false, "releases.win-arm64.json"));
        Assert.Equal("1.5.0", await Releases.NewestAsync(Get, true, "releases.win-arm64.json"));
        asked.Clear();
        Assert.Equal("1.4.0", await Releases.NewestAsync(Get, false, "releases.win.json"));
        // The question that GitHub answers only a few times an hour isn't used up without need.
        Assert.Single(asked);
        // No connection isn't the same as a list that isn't there.
        asked.Clear();
        Assert.Null(await Releases.NewestAsync(a => { asked.Add(a); throw new HttpRequestException("No connection"); }, false, "releases.win-arm64.json"));
        Assert.Single(asked);
    }

    [Fact]
    public void Test_versions_are_only_looked_for_by_whoever_chose_them()
    {
        Assert.False(Releases.WantsTests(root));
        File.WriteAllText(Place, """{ "UpdatesChecked": "2026-12-01T00:00:00+00:00" }""");
        Assert.Equal("Nothing was changed.", Change("test-versions", "on", _ => false));
        Assert.False(Releases.WantsTests(root));
        Change("test-versions", "on", _ => true);
        Assert.True(Releases.WantsTests(root));
        // With a check once a week, the window would otherwise find none for days.
        Assert.False(Saved.ContainsKey("UpdatesChecked"));
        Change("test-versions", "off");
        Assert.False(Releases.WantsTests(root));
    }

    [Theory]
    [InlineData("omnigraft settings th", "theme")]
    [InlineData("omnigraft settings theme ", "system,light,dark,--json")]
    [InlineData("omnigraft update ", "install,--json")]
    public void Tab_offers_settings_and_their_choices(string line, string offered)
    {
        var words = line.Split(' ');
        Assert.Equal(offered.Split(',').Order(), Completion.After(Completion.Forms(Help.Text), words[1..^1], words[^1], _ => []).All.Select(o => o.Text).Order());
    }
}
