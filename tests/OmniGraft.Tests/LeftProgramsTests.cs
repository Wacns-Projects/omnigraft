using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Only with made-up programs. ProgramTableTests has real ones.
public sealed class LeftProgramsTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);
    private readonly string folder = Directory.CreateTempSubdirectory("omnigraft-left").FullName;
    private readonly Account home;
    private readonly MadeUpPrograms table = new();
    private readonly LeftWatch watch;
    private DateTimeOffset now = Noon;

    public LeftProgramsTests()
    {
        home = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\a", HomeDir = Path.Combine(folder, "home") };
        watch = new(table, () => now);
    }
    public void Dispose() => Directory.Delete(folder, true);

    private Agent Session(int process, string id = "one", int second = 0) => new(home, id, AgentState.Working, null) { Process = process, Started = Noon.AddSeconds(second), Folder = @"C:\work\shop" };
    private Agent OfCodex(string id, int terminal, int server = 0) => new(Account.Default(Provider.ChatGpt), id, AgentState.Working, null) { Terminal = terminal, Server = server, Folder = @"C:\work\report" };
    private IReadOnlyList<LeftProgram> Look() => watch.Look([home]);

    /// Claude Code (10) runs a shell (11), which runs a server (12). Then Claude Code and the shell end.
    private ProgramId Left(ProgramFacts? facts = null, string name = "node", Action? more = null)
    {
        table.Start(10, 1, "claude");
        table.Start(11, 10, "bash", 1);
        var id = table.Start(12, 11, name, 2, facts ?? new(@"C:\tools\node.exe", "vite.js", @"C:\work\shop\web"));
        more?.Invoke();
        watch.Note([Session(10)]);
        table.End(10, 11);
        now = Noon.AddMinutes(1);
        watch.Note([]);
        return id;
    }

    [Fact]
    public void What_a_session_started_is_listed_once_the_session_has_ended()
    {
        table.Start(10, 1, "claude");
        table.Start(11, 10, "bash", 1);
        var id = table.Start(12, 11, "node", 2, new(@"C:\tools\node.exe", "vite.js"));
        table.Start(13, 12, "esbuild", 3);
        table.Start(20, 1, "node", 1);
        (table.Listening[12], table.Listening[13], table.Listening[20]) = ([5173], [3000, 5173], [80]);
        watch.Note([Session(10)]);
        Assert.Empty(Look());

        table.End(10, 11);
        watch.Note([]);
        var left = Assert.Single(Look());
        Assert.Equal((id, Provider.Claude, "one", @"C:\work\shop", home, 20L, ""), (left.Id, left.App, left.Session, left.Folder, left.Home, left.Memory, left.WhyNot));
        Assert.Equal([3000, 5173], left.Ports);
        Assert.Equal("node (vite.js), esbuild", left.Called);
    }

    [Theory]
    [InlineData("codex", Provider.ChatGpt), InlineData("agy", Provider.Antigravity), InlineData("kimi", Provider.Kimi), InlineData("grok", Provider.Grok)]
    public void The_commands_of_the_other_apps_count_too(string name, Provider app)
    {
        table.Start(10, 1, name, 0, new(@"C:\tools\x.exe", Folder: @"C:\work\blog"));
        table.Start(11, 10, "node", 1);
        watch.Note([]);
        table.End(10);
        var left = Assert.Single(Look());
        Assert.Equal((app, "", @"C:\work\blog", ""), (left.App, left.Session, left.Folder, left.WhyNot));
    }

    /// Such as the server that an agent of another maker started, which has a name of Grok's too.
    [Theory]
    [InlineData("agent"), InlineData("kimi"), InlineData("grok-1.0.116-windows-x86_64")]
    public void Another_program_with_the_name_of_an_agent_is_one_like_all_others(string name)
    {
        table.Others.Add(12);
        Left(new(@"C:\tools\x.exe", Folder: @"C:\work\shop"), name);
        Assert.Equal((name, Provider.Claude, ""), Assert.Single(Look()) is var left ? (left.Called, left.App, left.WhyNot) : default);
    }

    [Theory]
    [InlineData("agent"), InlineData("gork"), InlineData("kimi"), InlineData("grok-1.0.116-windows-x86_64")]
    public void One_whose_file_is_not_known_is_no_session_but_nothing_with_it_is_stopped(string name)
    {
        // What it started isn't said to be of Grok or Kimi.
        table.Start(20, 1, name, 0, new(""));
        table.Start(21, 20, "node", 1);
        watch.Note([]);
        table.End(20);
        watch.Note([]);
        Assert.Empty(Look());
        // Below something that was left it would end too, and beside it nobody knows where it works.
        Left(more: () => table.Start(13, 12, name, 3, new("")));
        Assert.Equal("An agent runs below it and would end too.", Assert.Single(Look()).WhyNot);
        table.End(13);
        table.Start(30, 1, name, 4, new(""));
        Assert.StartsWith("An agent works in the same folder, or it isn’t known where", Assert.Single(Look()).WhyNot);
    }

    [Fact]
    public void A_program_that_nobody_saw_an_agent_start_is_not_listed()
    {
        table.Start(12, 11, "node", 2);
        // A claude without the file of a session, such as one of its servers, proves nothing.
        table.Start(20, 1, "claude");
        table.Start(21, 20, "node", 1);
        watch.Note([]);
        table.End(20);
        watch.Note([]);
        Assert.Empty(Look());
    }

    [Fact]
    public void A_number_that_was_given_again_proves_nothing()
    {
        table.Start(10, 1, "claude", 100);
        // It is older than the session with the number of its parent.
        table.Start(11, 10, "node", 50);
        // The number is right, but the session's file is of another time.
        table.Start(30, 1, "claude", 7);
        table.Start(31, 30, "node", 8);
        watch.Note([Session(10, second: 100), Session(30, "two")]);
        table.End(10, 30);
        Assert.Empty(Look());

        // One of ours ended, and its number belongs to another program now.
        Left();
        table.Start(12, 1, "node", 90);
        Assert.Empty(Look());
        // What that one starts has a parent for certain, and it isn't ours.
        table.Start(40, 12, "node", 91);
        watch.Note([]);
        Assert.Empty(Look());
    }

    [Fact]
    public void What_began_after_its_parent_was_last_seen_is_unsure_and_cannot_be_stopped()
    {
        table.Start(10, 1, "claude");
        table.Start(11, 10, "bash", 1);
        watch.Note([Session(10)]);
        now = Noon.AddSeconds(10);
        table.End(10, 11);
        table.Start(12, 11, "node", 8);
        watch.Note([]);
        table.Start(13, 12, "node", 9);
        watch.Note([]);
        var left = Assert.Single(Look());
        Assert.Contains("isn’t certain", left.WhyNot);
        Assert.Equal(LeftEnd.Refused, watch.Stop(left, []).End);
        Assert.Equal(4, table.Running.Count + 2);

        // Much later the number says nothing at all.
        now = Noon.AddMinutes(5);
        table.Start(14, 11, "node", 290);
        watch.Note([]);
        Assert.Single(Look());
    }

    [Fact]
    public void A_session_inside_another_one_is_over_only_when_both_are()
    {
        table.Start(10, 1, "claude");
        table.Start(20, 10, "claude", 1);
        table.Start(21, 20, "node", 2);
        watch.Note([Session(10), Session(20, "two", 1)]);
        table.End(20);
        watch.Note([Session(10)]);
        Assert.Empty(Look());
        table.End(10);
        Assert.Equal("two", Assert.Single(Look()).Session);
    }

    [Fact]
    public void Below_the_server_of_Codex_nothing_is_listed_while_it_runs()
    {
        table.Start(10, 1, "codex");
        table.Start(20, 10, "codex", 1);
        table.Start(21, 20, "node", 2);
        watch.Note([OfCodex("one", 10, 20)]);
        table.End(10);
        watch.Note([]);
        Assert.Empty(Look());
        table.End(20);
        // Any of its conversations can have started it.
        Assert.Equal(("", ""), (Assert.Single(Look()).Session, Look()[0].WhyNot));
    }

    [Fact]
    public void The_session_of_Codex_is_named_only_when_it_can_be_no_other()
    {
        table.Start(10, 1, "codex");
        table.Start(11, 10, "node", 1);
        watch.Note([OfCodex("one", 10)]);
        table.Start(12, 10, "node", 2);
        watch.Note([OfCodex("one", 10), OfCodex("two", 10)]);
        table.End(10);
        Assert.Equal(["", "one"], Look().Select(l => l.Session));
        Assert.All(Look(), l => Assert.Equal(@"C:\work\report", l.Folder));
    }

    [Fact]
    public void One_whose_conversation_is_open_again_stays()
    {
        Left();
        watch.Note([Session(99)]);
        Assert.Contains("open again", Assert.Single(Look()).WhyNot);
    }

    [Theory]
    [InlineData("chrome"), InlineData("msedge"), InlineData("firefox"), InlineData("Code"), InlineData("cursor"), InlineData("explorer"), InlineData("omnigraft"), InlineData("OmniGraft")]
    public void What_was_merely_opened_is_not_listed_nor_what_the_person_does_in_it(string name)
    {
        table.Start(10, 1, "claude");
        table.Start(11, 10, name, 1);
        table.Start(12, 11, "node", 2);
        watch.Note([Session(10)]);
        table.End(10);
        Assert.Empty(Look());
        table.End(11);
        watch.Note([]);
        Assert.Empty(Look());
    }

    [Fact]
    public void A_browser_without_a_window_is_listed_with_its_parts()
    {
        table.Start(10, 1, "claude");
        table.Graphical.UnionWith([11, 12]);
        table.Start(11, 10, "chrome", 1, new(@"C:\tools\chrome.exe", IsHeadless: true));
        table.Start(12, 11, "chrome", 2);
        watch.Note([Session(10)]);
        table.End(10);
        watch.Note([]);
        var left = Assert.Single(Look());
        Assert.Equal(("chrome", 2), (left.Called, left.Parts.Count));
    }

    public static TheoryData<string, string> Reasons => new() { { "rights", "administrator" }, { "windows", "part of Windows" }, { "typed", "typing" }, { "window", "window" }, { "agent", "agent runs below" }, { "ours", "OmniGraft was started" } };

    [Theory, MemberData(nameof(Reasons))]
    public void What_must_stay_has_a_reason_and_is_never_ended(string what, string reason)
    {
        var system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "svchost.exe");
        Left(what switch { "rights" => new("", WhyNot: "It runs as administrator or for somebody else."), "windows" => new(system), "typed" => new(@"C:\tools\pwsh.exe", IsTyped: true), _ => null });
        if (what == "window") table.Windows.Add(12);
        if (what == "agent") table.Start(13, 12, "claude", 3);
        if (what == "ours") table.Start(13, 12, "omnigraft", 3);
        var left = Assert.Single(Look());
        Assert.Contains(reason, left.WhyNot);
        var said = watch.Stop(left with { WhyNot = "" }, []);
        Assert.Equal(LeftEnd.Refused, said.End);
        Assert.Contains(reason, said.Why);
        Assert.Empty(table.Done);
    }

    [Fact]
    public void One_that_had_a_window_can_belong_to_the_person_also_after_it_was_closed()
    {
        table.Start(10, 1, "claude");
        table.Start(11, 10, "tool", 1);
        table.Windows.UnionWith([10, 11]);
        table.Start(12, 10, "node", 1);
        watch.Note([Session(10)]);
        table.Start(13, 11, "node", 2);
        watch.Note([Session(10)]);
        table.Windows.Clear();
        table.End(10, 11);
        watch.Note([]);
        // The window of the session itself says nothing.
        Assert.Equal([(13, false), (12, true)], Look().Select(l => (l.Id.Number, l.WhyNot.Length == 0)));
    }

    [Fact]
    public void Stopping_ends_it_and_what_it_started()
    {
        Left(more: () =>
        {
            table.Start(13, 12, "esbuild", 3);
            table.Start(16, 12, "conhost", 2);
            table.Start(50, 1, "node", 1);
        });
        var left = Assert.Single(Look());
        Assert.Equal("", left.WhyNot);
        Assert.Equal(LeftEnd.Stopped, watch.Stop(left, []).End);
        Assert.Equal([16, 50], table.Running.Select(p => p.Id.Number).Order());
        // Each is asked before any is ended, whoever starts others goes first, and all are let go.
        Assert.Equal(["ask 12", "ask 13", "end 12", "end 13"], table.Done.Where(d => !d.StartsWith("let")));
        Assert.Equal(2, table.Done.Count(d => d.StartsWith("let")));
    }

    [Theory, InlineData("chrome", false), InlineData("tool", true)]
    public void With_something_open_below_it_nothing_is_ended(string name, bool hasWindow)
    {
        // Windows would end that together with its starter.
        Left(more: () => { table.Start(13, 12, "esbuild", 3); table.Start(14, 13, name, 4); if (hasWindow) table.Windows.Add(14); });
        var left = Assert.Single(Look(), l => l.Id.Number == 12);
        Assert.Contains("could end with it", left.WhyNot);
        Assert.Equal(LeftEnd.Refused, watch.Stop(left with { WhyNot = "" }, []).End);
        Assert.Empty(table.Done);
    }

    [Fact]
    public void One_further_below_whose_starter_has_ended_is_remembered_also_after_a_restart()
    {
        var file = Path.Combine(folder, LeftWatch.FileName);
        var its = new LeftWatch(table, () => now, file);
        table.Start(10, 1, "claude");
        table.Start(12, 10, "node", 2);
        table.Start(13, 12, "cmd", 3);
        table.Start(14, 13, "tool", 4);
        its.Note([Session(10)]);
        its.Note([Session(10)]);
        table.End(10, 13);
        its.Note([]);
        its = new(table, () => now, file);
        its.Note([]);
        Assert.Contains("could end with it", its.Look([]).Single(l => l.Id.Number == 12).WhyNot);
    }

    [Fact]
    public void One_that_begins_just_then_was_in_no_question_and_is_only_named()
    {
        Left();
        table.WhenEnded = number => { if (number == 12) table.Start(18, 12, "node", 70, new(@"C:\tools\node.exe", "migrate.js")); };
        var said = watch.Stop(Assert.Single(Look()), []);
        Assert.Equal((LeftEnd.Partly, "node (migrate.js)"), (said.End, Assert.Single(said.Still!).Called));
        Assert.Contains(table.Running, p => p.Id.Number == 18);
        Assert.DoesNotContain("end 18", table.Done);
    }

    [Fact]
    public void When_more_would_end_than_was_asked_about_nothing_ends_and_it_is_asked_again()
    {
        Left(more: () => { table.Start(13, 12, "tool", 3, new(@"C:\tools\tool.exe", "backup.js")); table.Seen.Add(13); });
        // While the question is open, the other one's state changes, so that it would end too.
        table.Seen.Clear();
        var all = Assert.Single(Look());
        var asked = all with { Parts = [all.Parts[0]] };
        var said = watch.Stop(asked, []);
        Assert.Equal((LeftEnd.Changed, 2), (said.End, said.Now!.Parts.Count));
        Assert.Empty(table.Done);
        Assert.Equal(LeftEnd.Stopped, watch.Stop(said.Now, []).End);
        // Fewer than were asked about are no reason to ask again.
        table.Done.Clear();
        Left(more: () => table.Start(13, 12, "tool", 3));
        var both = Assert.Single(Look());
        table.End(13);
        Assert.Equal((LeftEnd.Stopped, "end 12"), (watch.Stop(both, []).End, Assert.Single(table.Done, d => d.StartsWith("end"))));
    }

    [Fact]
    public void What_a_left_program_starts_later_is_not_the_agents()
    {
        // Such as a server for programs, by which a person starts one of their own days later.
        Left();
        now = Noon.AddDays(3);
        table.Start(13, 12, "node", 259_000, new(@"C:\tools\node.exe", "shop.js"));
        watch.Note([]);
        var left = Assert.Single(Look());
        Assert.Contains("a part can be yours", left.WhyNot);
        Assert.Equal(LeftEnd.Refused, watch.Stop(left with { WhyNot = "" }, []).End);
        Assert.Empty(table.Done);
    }

    [Fact]
    public void Every_conversation_that_the_command_had_counts_also_after_a_restart()
    {
        var file = Path.Combine(folder, LeftWatch.FileName);
        LeftWatch New() => new(table, () => now, file);
        var its = New();
        table.Start(10, 1, "claude");
        table.Start(12, 10, "node", 2);
        its.Note([Session(10)]);
        its.Note([Session(10)]);
        // After /clear it is another one, which is kept at once. Then OmniGraft and the command end.
        its.Note([Session(10, "two")]);
        its = New();
        its.Note([Session(10, "three")]);
        table.End(10);
        its.Note([]);
        its = New();
        its.Note([]);
        Assert.Equal("", Assert.Single(its.Look([home])).WhyNot);
        foreach (var id in new[] { "one", "two", "three" })
        {
            its.Note([Session(99, id) with { Folder = @"D:\elsewhere" }]);
            Assert.Contains("open again", Assert.Single(its.Look([home])).WhyNot);
        }
    }

    [Fact]
    public void One_that_ended_meanwhile_is_not_mistaken_for_the_one_with_its_number()
    {
        Left();
        var left = Assert.Single(Look());
        table.Start(12, 1, "node", 500);
        Assert.Equal(LeftEnd.Gone, watch.Stop(left, []).End);
        Assert.Empty(table.Done);
    }

    [Fact]
    public void An_open_app_is_named_once_and_its_server_goes_with_it()
    {
        void Opens(int number, int parent, string name)
        {
            table.Start(number, parent, name, 5);
            table.OpenApps[number] = (Provider.ChatGpt, name == "codex" ? "Codex" : "ChatGPT");
            table.Homes[number] = @"C:\codex";
        }
        Left();
        Assert.Empty(Assert.Single(Look()).MayBeUsedBy);
        Opens(50, 1, "ChatGPT");
        Opens(51, 50, "codex");
        var left = Assert.Single(Look());
        Assert.Equal("", left.WhyNot);
        Assert.Equal(["ChatGPT"], left.MayBeUsedBy);
        // One of its own, such as that of an editor.
        Opens(52, 1, "codex");
        var said = watch.Stop(left, []);
        Assert.Equal(LeftEnd.Changed, said.End);
        Assert.Equal(["ChatGPT", "Codex"], said.Now!.MayBeUsedBy);
        Assert.Empty(table.Done);
        // Those that were closed meanwhile are no news.
        table.End(50, 51, 52);
        Assert.Equal(LeftEnd.Stopped, watch.Stop(said.Now, []).End);
    }

    [Fact]
    public void One_whose_conversation_was_opened_during_the_question_is_not_ended()
    {
        Left();
        var left = Assert.Single(Look());
        Assert.Equal("", left.WhyNot);
        Assert.Equal(LeftEnd.Refused, watch.Stop(left, [Session(99)]).End);
        Assert.Empty(table.Done);
    }

    [Fact]
    public void What_would_not_end_is_named()
    {
        Left();
        table.Stuck.Add(12);
        var said = watch.Stop(Assert.Single(Look()), []);
        Assert.Equal((LeftEnd.Partly, "node (vite.js)"), (said.End, Assert.Single(said.Still!).Called));
    }

    [Fact]
    public void The_notes_are_there_again_after_a_restart()
    {
        var file = Path.Combine(folder, LeftWatch.FileName);
        LeftWatch New(bool saves = true) => new(table, () => now, file, saves);
        table.Start(10, 1, "claude");
        table.Start(11, 10, "node", 1, new(@"C:\tools\node.exe", "vite.js"));
        table.Start(12, 10, "short-lived", 1);
        var first = New();
        var session = Session(10) with { Chat = new(home, "one", @"C:\b\one", "A private title", @"C:\work\shop", Noon) };
        first.Note([session]);
        table.End(12);
        first.Note([session]);
        table.End(10);
        Assert.Equal("A private title", Assert.Single(first.Look([home])).Title);
        first.Note([]);
        // Neither the title, nor the script, nor what was gone after a moment.
        Assert.DoesNotContain("private", File.ReadAllText(file));
        Assert.DoesNotContain("vite", File.ReadAllText(file));
        Assert.DoesNotContain("short-lived", File.ReadAllText(file));

        var left = Assert.Single(New(saves: false).Look([home]));
        Assert.Equal(("one", @"C:\work\shop", home, ""), (left.Session, left.Folder, left.Home, left.WhyNot));
        File.WriteAllText(file, "{ \"V\": 1, \"Programs\": [ null, {} ]");
        Assert.Empty(New().Look([home]));
    }

    [Fact]
    public void Nothing_is_written_while_nothing_changes()
    {
        var file = Path.Combine(folder, LeftWatch.FileName);
        var its = new LeftWatch(table, () => now, file);
        its.Note([]);
        Assert.False(File.Exists(file));
        table.Start(10, 1, "claude");
        table.Start(11, 10, "node", 1);
        for (var i = 0; i < 3; i++) its.Note([Session(10)]);
        Assert.True(File.Exists(file));
        File.Delete(file);
        for (now = Noon; now < Noon.AddMinutes(5); now = now.AddSeconds(20)) its.Note([Session(10)]);
        Assert.False(File.Exists(file));
    }
}
