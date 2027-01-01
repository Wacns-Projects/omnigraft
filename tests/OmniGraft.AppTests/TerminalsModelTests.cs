using System.Text.Json;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// What may go in and out of a terminal in OmniGraft. The page is played by the test, with the messages that the real one sends.
public sealed class TerminalsModelTests
{
    public TerminalsModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly FakeBackend backend = new();
    private readonly List<JsonElement> told = [];
    private readonly List<string> asked = [], copied = [], opened = [];
    private bool agrees;
    private string? clipboard;

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 2000); await Task.Delay(5); } }
    private static string Kind(JsonElement its) => its.GetProperty("type").GetString()!;
    private IEnumerable<JsonElement> Told(string type) => told.Where(t => Kind(t) == type);

    private async Task<(MainModel Model, TerminalsModel Its)> Loaded()
    {
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var its = model.OwnTerminals;
        its.Send = text => told.Add(JsonDocument.Parse(text).RootElement.Clone());
        (its.Asks, its.ReadClipboard, its.WriteClipboard, its.OpenLink) = (text => { asked.Add(text); return agrees; }, () => clipboard, copied.Add, opened.Add);
        its.Heard("""{"type":"ready"}""");
        return (model, its);
    }

    private async Task<FakeTerminal> Open(TerminalsModel its, Account? account = null)
    {
        Assert.Null(await its.OpenAsync(account));
        var (tab, before) = (its.Tabs[^1], backend.Started.Count);
        its.Heard($$"""{"type":"opened","id":{{tab.Id}},"columns":90,"rows":20}""");
        await Until(() => tab.IsRunning);
        return backend.Started[before].Its;
    }

    [Fact]
    public async Task A_program_starts_in_the_size_of_its_page_and_says_what_it_has_to_say()
    {
        var (model, its) = await Loaded();
        var run = await Open(its, model.Rows.First(r => r.Name == "work").Account);
        Assert.Equal(("work", (90, 20)), (backend.Started[0].Program, run.Sizes[0]));
        Assert.Equal(["open", "show"], told.Select(Kind).Where(k => k is "open" or "show").TakeLast(2));
        run.Say("Hel"); run.Say("lo ─ 漢");
        await Until(() => Told("output").Any());
        Assert.Equal("Hello ─ 漢", string.Concat(Told("output").Select(o => o.GetProperty("text").GetString())));
        // Only what was sent can have been drawn.
        its.Heard("""{"type":"ack","id":1,"count":5}"""); its.Heard("""{"type":"ack","id":1,"count":999999}""");
        Assert.Equal(9, run.Acknowledged);
        its.Heard("""{"type":"input","id":1,"text":"ls\r"}"""); its.Heard("""{"type":"resize","id":1,"columns":40,"rows":10}""");
        Assert.Equal(("ls\r", (40, 10)), (run.Typed.Single(), run.Sizes[^1]));
        Assert.True(model.IsAtWork);
        Assert.Equal("1 terminal is open in OmniGraft", its.Line);
        run.End(3);
        await Until(() => its.Tabs[0].State == TerminalState.Ended);
        Assert.Equal(("ended with code 3", 0), (its.Tabs[0].Note, its.Running));
        Assert.Single(Told("ended"));
        its.Heard("""{"type":"input","id":1,"text":"x"}""");
        Assert.Single(run.Typed);
    }

    [Fact]
    public async Task Several_lines_are_pasted_only_after_a_question()
    {
        var (model, its) = await Loaded();
        await Open(its);
        var tab = 1;
        void Paste(bool bracketed = false) => its.Heard($$"""{"type":"paste","id":{{tab}},"bracketed":{{(bracketed ? "true" : "false")}}}""");
        string? Pasted() => Told("paste").LastOrDefault() is { ValueKind: JsonValueKind.Object } last ? last.GetProperty("text").GetString() : null;
        Paste();
        Assert.Empty(Told("paste"));
        // One line and its line break: Enter is still up to the person.
        clipboard = "echo \u001b[31mhi\r\n"; Paste();
        Assert.Equal("echo [31mhi", Pasted());
        Assert.Empty(asked);
        clipboard = "one\r\ntwo\r\nthree"; Paste();
        Assert.Equal("echo [31mhi", Pasted());
        Assert.StartsWith("Paste 3 lines?", Assert.Single(asked));
        Assert.EndsWith("one\ntwo\nthree", asked[0]);
        agrees = true; Paste();
        Assert.Equal("one\ntwo\nthree", Pasted());
        // What ran in PowerShell before can have left it saying that it takes them as one.
        agrees = false; asked.Clear(); Paste(bracketed: true);
        Assert.Single(asked);
        // A program that takes it as one text gets it without a question, and the page looks whether that is still so.
        await Open(its, model.Rows.First(r => r.Name == "work").Account);
        (tab, _) = (2, asked.RemoveAll(_ => true)); Paste(bracketed: true);
        Assert.Empty(asked);
        Assert.True(Told("paste").Last().GetProperty("bracketed").GetBoolean());
        var before = Told("paste").Count();
        clipboard = new('x', TerminalText.LongestPaste + 1); Paste();
        Assert.Equal(before, Told("paste").Count());
        Assert.Contains("too long", its.Problem);
    }

    [Fact]
    public async Task What_a_program_writes_opens_and_copies_nothing_by_itself()
    {
        var (_, its) = await Loaded();
        await Open(its);
        its.Heard("""{"type":"link","text":"file:///C:/Windows/notepad.exe"}""");
        Assert.Empty(asked);
        Assert.Contains("isn’t the address of a web page", its.Problem);
        its.Heard("""{"type":"link","text":"https://example.com/a"}""");
        Assert.EndsWith("https://example.com/a", Assert.Single(asked));
        Assert.Empty(opened);
        agrees = true;
        its.Heard("""{"type":"link","text":"https://example.com/a"}""");
        Assert.Equal("https://example.com/a", Assert.Single(opened));
        its.Heard(JsonSerializer.Serialize(new { type = "title", id = 1, text = "\u0007" + new string('x', 400) }));
        Assert.Equal(TerminalText.LongestTitle, its.Tabs[0].Title.Length);
        its.Heard("""{"type":"title","id":1,"text":"C:\\Windows\\System32\\cmd.exe"}""");
        Assert.Equal("PowerShell", its.Tabs[0].Label);
        its.Heard("""{"type":"copy","text":"chosen"}""");
        Assert.Equal("chosen", Assert.Single(copied));
        foreach (var wrong in new[] { "", "{", "[]", "{}", """{"type":"input"}""", """{"type":"input","id":"1"}""", """{"type":"input","id":99,"text":"x"}""", """{"type":"made-up","id":1}""", """{"type":"ack","id":1,"count":-5}""" }) its.Heard(wrong);
        Assert.Empty(backend.Started[0].Its.Typed);
        Assert.Equal(0, backend.Started[0].Its.Acknowledged);
    }

    [Fact]
    public async Task A_saved_command_is_typed_and_not_sent()
    {
        var (_, its) = await Loaded();
        its.Type(new(Guid.NewGuid(), "", "git status"));
        Assert.Contains("Open a terminal first", its.Problem);
        var run = await Open(its);
        its.Type(new(Guid.NewGuid(), "", "git status\r\n"));
        Assert.Equal("git status", Assert.Single(run.Typed));
        Assert.Equal("", its.Problem);
    }

    [Fact]
    public async Task Two_stand_beside_each_other_and_closing_one_leaves_the_other()
    {
        var (_, its) = await Loaded();
        var (first, second, third) = (await Open(its), await Open(its), await Open(its));
        Assert.Same(its.Tabs[2], its.Active);
        int[] Panes() => [.. Told("show").Last().GetProperty("panes").EnumerateArray().Select(p => p.GetProperty("id").GetInt32())];
        Assert.Equal([3], Panes());
        its.SwitchSplit();
        Assert.Equal([3, 1], Panes());
        Assert.Equal(("second", "", "first"), (its.Tabs[0].Note, its.Tabs[1].Note, its.Tabs[2].Note));
        its.Heard("""{"type":"active","id":1}""");
        its.Select(its.Tabs[1]);
        Assert.Equal([3, 2], Panes());
        its.Heard("""{"type":"key","text":"next"}""");
        Assert.Same(its.Tabs[2], its.Active);
        Assert.Equal([3, 2], Panes());
        // PowerShell with nothing in it is closed without a question.
        Assert.True(await its.CloseAsync(its.Tabs[2]));
        Assert.Empty(asked);
        Assert.True(third.IsClosed);
        Assert.Equal([2], Panes());
        Assert.False(its.IsSplit);
        second.Programs.Add(4242);
        Assert.Same(its.Tabs[1], its.TabOf(4242));
        Assert.False(await its.CloseAsync(its.Tabs[1]));
        Assert.StartsWith("Close the terminal “PowerShell”?", Assert.Single(asked));
        Assert.False(second.IsClosed || its.MayCloseAll());
        agrees = true;
        Assert.True(its.MayCloseAll());
        await its.CloseAllAsync();
        Assert.True(first.IsClosed && second.IsClosed && its.IsEmpty);
    }

    [Fact]
    public async Task Quitting_asks_when_something_runs_and_ends_all_of_it()
    {
        var (model, its) = await Loaded();
        var (question, answer) = ("", false);
        model.AgreesTo = text => { question = text; return answer; };
        Assert.False(model.IsAtWork);
        var shell = await Open(its);
        // An update that comes by itself waits for any of them.
        Assert.True(model.IsAtWork);
        Assert.True(model.MayEndPages("Quit OmniGraft?"));
        var session = await Open(its, model.Rows.First(r => r.Name == "work").Account);
        Assert.True(model.AsksToEndPages);
        Assert.False(model.MayEndPages("Quit OmniGraft?"));
        Assert.Equal("Quit OmniGraft?\n\n1 terminal in OmniGraft is in use and ends with it. What runs there is cut off.", question);
        model.Quit();
        Assert.True(shell.IsClosed && session.IsClosed);
    }

    [Fact]
    public async Task A_new_page_gets_all_terminals_again_and_the_programs_go_on()
    {
        var (_, its) = await Loaded();
        var run = await Open(its);
        run.Say("12345");
        await Until(() => Told("output").Any());
        its.PageLost();
        // What it never drew doesn't hold the program up.
        Assert.Equal(5, run.Acknowledged);
        told.Clear();
        run.Say("after");
        await Task.Delay(30);
        Assert.Empty(told);
        its.Heard("""{"type":"ready"}""");
        Assert.Equal("after", Assert.Single(Told("output")).GetProperty("text").GetString());
        its.Heard("""{"type":"opened","id":1,"columns":90,"rows":20}""");
        Assert.Equal([(90, 20), (90, 21), (90, 20)], run.Sizes);
        Assert.Single(backend.Started);
    }

    [Fact]
    public async Task What_is_wrong_is_said_beside_the_account_and_opens_nothing()
    {
        var (model, its) = await Loaded();
        var shown = 0;
        model.ShowTerminals = () => { shown++; return true; };
        var row = model.Rows.First(r => r.Name == "work");
        backend.PlanProblem = new GraftException("The folder is gone.");
        Assert.Equal("The folder is gone.", await model.OpenHereAsync(row));
        Assert.Equal(("The folder is gone.", 0, true), (row.Opened, shown, its.IsEmpty));
        backend.PlanProblem = null;
        Assert.Null(await model.OpenHereAsync(row));
        Assert.Equal(("Opened a terminal in OmniGraft.", 1), (row.Opened, shown));
        // Without WebView2 nothing says that it was opened, and the terminal outside is offered.
        model.ShowTerminals = () => false;
        Assert.Equal(await model.OpenHereAsync(row), row.Opened);
        Assert.EndsWith("“Open terminal as this account” in the menu of an account works without it.", row.Opened);
        while (its.Tabs.Count < TerminalsModel.Most) Assert.Null(await its.OpenAsync(null));
        Assert.Contains("Close one first", await its.OpenAsync(null));
    }

    [Fact]
    public void The_line_of_an_account_is_the_one_of_a_terminal_outside_without_a_shell()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var store = new AccountStore(root);
            var opener = new TerminalOpener(store, _ => @"C:\Made up\omnigraft.exe") { Home = root };
            var plan = opener.Plan(Account.Default(Provider.Claude));
            Assert.Equal((@"C:\Made up\omnigraft.exe", root, false), (plan.FileName, plan.WorkingDirectory, plan.UseShellExecute));
            Assert.Equal(CommandTool.Run(Account.Default(Provider.Claude), [], null), string.Join(' ', plan.ArgumentList));
            Assert.Throws<GraftException>(() => opener.Plan(Account.Default(Provider.Claude), Path.Combine(root, "missing")));
            var refusing = new TerminalOpener(store, _ => "") { Home = root, Refuse = _ => throw new GraftException("no") };
            Assert.Throws<GraftException>(() => refusing.Plan(Account.Default(Provider.Claude)));
            var shell = Terminals.PowerShell([new(Terminals.Older, "", "old.exe"), new(Terminals.Newer, "", "new.exe")], root);
            Assert.Equal(("new.exe", "-NoLogo"), (shell.FileName, Assert.Single(shell.ArgumentList)));
            Assert.Throws<GraftException>(() => Terminals.PowerShell([new(Terminals.Usual, "", "cmd.exe")], root));
        }
        finally { Files.DeleteTree(root); }
    }
}
