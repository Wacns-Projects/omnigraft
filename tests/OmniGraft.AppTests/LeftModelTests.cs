using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class LeftModelTests
{
    private static readonly DateTimeOffset Noon = new(2030, 5, 14, 12, 0, 0, default);
    private static readonly Account Home = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\a", HomeDir = @"C:\b" };
    private readonly FakeBackend backend = new();
    private readonly LeftModel model;
    private readonly List<string> asked = [];

    public LeftModelTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        model = new(backend, () => [Home], () => Noon) { Confirm = text => { asked.Add(text); return true; } };
    }

    internal static LeftProgram One(int number, string why = "", Account? home = null, string folder = @"C:\work\shop") => new(new(number, Noon.AddMinutes(-number)), Provider.Claude)
    {
        Parts = [new(new(number, Noon.AddMinutes(-number)), "node", "vite.js"), new(new(number + 1000, Noon), "esbuild", "")], Folder = folder, Title = "Try the checkout", Home = home ?? Home, Memory = 10 << 20, Ports = [3000 + number], WhyNot = why,
    };

    [Fact]
    public async Task A_line_says_how_much_is_left_and_each_has_its_group()
    {
        await model.LookAsync();
        Assert.Equal(("", false, true), (model.Line, model.HasLeft, model.IsEmpty));
        backend.StillRunning.AddRange([One(1), One(2, "It isn’t certain."), One(3)]);
        await model.LookAsync();
        Assert.Equal("3 programs still run from sessions that have ended: 30 MB, ports 3001, 3002 and 3003.", model.Line);
        Assert.Equal([1, 3], model.Sure.Select(r => r.Program.Id.Number));
        Assert.Equal([(true, false), (false, true)], model.Sure.Select(r => (r.IsFirst, r.IsLast)));
        var row = model.Sure[0];
        Assert.Equal(("node (vite.js), esbuild", "Claude: work · shop · “Try the checkout”"), (row.Title, row.Place));
        Assert.EndsWith(" · 10\u00A0MB · port\u00A03001 · 2\u00A0programs", row.Facts);
        Assert.Equal((false, "It isn’t certain."), (model.Unsure[0].CanStop, model.Unsure[0].Why));
        // The rows stay the same ones, so the keyboard stays where it is.
        await model.LookAsync();
        Assert.Same(row, model.Sure[0]);
    }

    [Fact]
    public async Task Only_the_chosen_one_is_stopped_after_a_question_that_names_it()
    {
        backend.StillRunning.AddRange([One(1), One(2), One(3, "It isn’t certain.")]);
        await model.LookAsync();
        model.Confirm = text => { asked.Add(text); return false; };
        Assert.False(await model.StopAsync(model.Sure[0]));
        Assert.Empty(backend.LeftStopped);
        foreach (var part in new[] { "node (vite.js)", "shop", "These 2 programs end: node (vite.js), esbuild.", "same folder and connections and found none", "can’t see every use", "saved in these programs is lost" }) Assert.Contains(part, asked[0]);

        model.Confirm = _ => true;
        Assert.False(await model.StopAsync(model.Unsure[0]));
        var row = model.Sure[0];
        backend.StoppingLeft = _ => { Assert.False(model.Sure[1].IsReady); return new(LeftEnd.Stopped); };
        Assert.True(await model.StopAsync(row));
        Assert.Equal(1, Assert.Single(backend.LeftStopped).Id.Number);
        // It stays with its answer until the list is opened again, but counts no more.
        Assert.Same(row, model.Sure[0]);
        Assert.Equal(("They were stopped.", false, true), (row.Answer, row.CanStop, model.Sure[1].IsReady));
        Assert.StartsWith("2 programs", model.Line);
        model.Forget();
        Assert.Equal(2, Assert.Single(model.Sure).Program.Id.Number);
    }

    [Theory]
    [InlineData(LeftEnd.Gone, "It had ended already.", false), InlineData(LeftEnd.Refused, "It wasn’t stopped. A reason.", true), InlineData(LeftEnd.Partly, "Still running: node. End it in Windows’ Task Manager.", true)]
    public async Task What_happened_is_said_beside_it(LeftEnd end, string words, bool canTryAgain)
    {
        backend.StillRunning.Add(One(1));
        backend.StoppingLeft = _ => new(end, end == LeftEnd.Refused ? "A reason." : "", [new(default, "node", "")]);
        await model.LookAsync();
        await model.StopAsync(model.Sure[0]);
        Assert.Equal((words, canTryAgain), (model.Sure[0].Answer, model.Sure[0].CanStop));
    }

    [Fact]
    public async Task Every_program_that_ends_is_named_and_more_are_asked_about_again()
    {
        var first = One(1) with { Parts = [.. new[] { "bash", "vite", "api", "redis", "postgres", "worker", "worker" }.Select((n, i) => new LeftPart(new(i + 1, Noon), n, ""))] };
        var more = first with { Parts = [first.Parts[0], new(new(9, Noon), "migrate", "")] };
        backend.StillRunning.Add(first);
        backend.StoppingLeft = its => its.Parts.Count == 7 ? new(LeftEnd.Changed, Now: more) : new(LeftEnd.Stopped);
        await model.LookAsync();
        Assert.Equal("bash, vite, api +3", model.Sure[0].Title);
        Assert.True(await model.StopAsync(model.Sure[0]));
        Assert.Contains("These 7 programs end: bash, vite, api, redis, postgres, worker (2 times).", asked[0]);
        Assert.StartsWith("More has come in", asked[1]);
        Assert.Contains("These 2 programs end: bash, migrate.", asked[1]);
        Assert.Equal([first, more], backend.LeftStopped);
        // A no to the second question counts too.
        backend.LeftStopped.Clear();
        backend.StillRunning.Add(first);
        model.Forget();
        await model.LookAsync();
        model.Confirm = text => !text.StartsWith("More");
        await model.StopAsync(model.Sure[0]);
        Assert.Equal([first], backend.LeftStopped);
        Assert.Equal(("Nothing was stopped.", true), (model.Sure[0].Answer, model.Sure[0].CanStop));
    }

    [Fact]
    public async Task An_open_app_leaves_the_button_and_is_named_first()
    {
        var its = One(1) with { MayBeUsedBy = ["ChatGPT"] };
        var more = its with { MayBeUsedBy = ["Antigravity", "ChatGPT"] };
        backend.StillRunning.Add(its);
        backend.StoppingLeft = p => p == its ? new(LeftEnd.Changed, Now: more) : new(LeftEnd.Stopped);
        await model.LookAsync();
        Assert.True(model.Sure[0].CanStop);
        Assert.True(await model.StopAsync(model.Sure[0]));
        Assert.StartsWith("ChatGPT is open. OmniGraft can’t see whether it uses this.\n\nStop node (vite.js)?", asked[0]);
        // Another one was opened while the question was there.
        Assert.StartsWith("An app was opened since.\n\nAntigravity and ChatGPT are open. OmniGraft can’t see whether they use this.\n\nStop node (vite.js)?", asked[1]);
        Assert.Equal([its, more], backend.LeftStopped);
    }

    [Theory]
    [InlineData(LeftEnd.Partly, "Still running: esbuild."), InlineData(LeftEnd.Refused, "It wasn’t stopped. A reason.")]
    public async Task An_answer_stays_also_when_the_program_left_the_list(LeftEnd end, string words)
    {
        backend.StillRunning.Add(One(1));
        backend.StoppingLeft = _ => { backend.StillRunning.Clear(); return new(end, "A reason.", [new(default, "esbuild", "")]); };
        await model.LookAsync();
        await model.StopAsync(model.Sure[0]);
        Assert.StartsWith(words, model.Sure[0].Answer);
        Assert.Equal((false, false), (model.Sure[0].CanStop, model.IsEmpty));
        await model.LookAsync();
        Assert.Single(model.Sure);
        model.Forget();
        Assert.True(model.IsEmpty);
    }

    /// The dialog can be closed meanwhile, and an update that installs by itself would end OmniGraft between two programs.
    [Fact]
    public async Task While_one_is_being_stopped_no_update_restarts_OmniGraft()
    {
        var main = new MainModel(backend, () => Noon);
        await main.LoadAsync();
        var left = main.Agents().Left;
        backend.StillRunning.Add(One(1));
        await left.LookAsync();
        left.Confirm = _ => true;
        var during = false;
        backend.StoppingLeft = _ => { during = main.IsAtWork; return new(LeftEnd.Stopped); };
        Assert.False(main.IsAtWork);
        await left.StopAsync(left.Sure[0]);
        Assert.Equal((true, false), (during, main.IsAtWork));
    }

    [Fact]
    public async Task A_look_that_fails_leaves_the_list_and_the_sessions_as_they_are()
    {
        backend.StillRunning.Add(One(1));
        var agents = new AgentsModel(backend, () => [Home], () => Noon, default);
        await agents.LookAsync();
        Assert.True(agents.Left.HasLeft);
        backend.LeftProblem = new InvalidOperationException();
        backend.Sessions = _ => [new(Home, "a", AgentState.Working, Noon)];
        await agents.LookAsync();
        Assert.Equal((true, 1), (agents.Left.HasLeft, agents.Rows.Count));
    }
}
