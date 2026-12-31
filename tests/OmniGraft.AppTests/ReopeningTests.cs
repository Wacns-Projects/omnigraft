using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>Accounts that were open when Windows ended come back when it starts OmniGraft.</summary>
public sealed class ReopeningTests
{
    private readonly FakeBackend backend = new() { EveryoneSignedIn = true };
    private readonly List<string> launched = [];
    private DateTimeOffset time = AppTests.Now;

    public ReopeningTests()
    {
        SynchronizationContext.SetSynchronizationContext(new OneThread());
        backend.Launching = a => { lock (launched) launched.Add(a.Name); backend.Open.Add(a.Name); };
    }

    private async Task<MainModel> Started(bool byWindows = true, bool isOn = true)
    {
        var model = new MainModel(backend, () => time);
        model.Settings.ReopenAfterRestart = isOn;
        model.Reopening.Begin(byWindows);
        await model.LoadAsync();
        await model.PollAsync();
        await model.ReopenAsync();
        return model;
    }

    private IEnumerable<string> Noted(MainModel model) => model.AllRows.Where(r => backend.LastOpen.Contains(MainModel.LinkTo(r))).Select(r => r.Name).Order();

    /// A session of Windows in which these were open.
    private async Task Before(params string[] names)
    {
        foreach (var name in names) backend.Open.Add(name);
        (await Started(byWindows: false)).Reopening.WindowsEnds();
        backend.Open.Clear();
    }

    [Fact]
    public async Task What_was_open_opens_again()
    {
        await Before("work", "new");
        var model = await Started();
        Assert.Equal(["new", "work"], launched.Order());
        Assert.Equal("", model.Message);
        Assert.Equal(["new", "work"], Noted(model));
    }

    [Fact]
    public async Task Nothing_opens_by_a_start_by_hand_or_while_it_is_off()
    {
        await Before("work");
        await Started(isOn: false);
        Assert.Empty(launched);
        // What was noted is forgotten with the choice.
        Assert.Empty(backend.LastOpen);
        await Before("work");
        await Started(byWindows: false);
        Assert.Empty(launched);
    }

    [Fact]
    public async Task One_that_is_open_already_is_left_alone()
    {
        await Before("work", "new");
        backend.Open.Add("work");
        await Started();
        Assert.Equal(["new"], launched);
    }

    [Fact]
    public async Task One_that_Windows_closed_first_counts_and_one_that_the_person_closed_doesnt()
    {
        backend.Open.UnionWith(["work", "new"]);
        var model = await Started(byWindows: false);
        backend.Open.Remove("new");
        await model.PollAsync();
        Assert.Equal(["work"], Noted(model));
        time += TimeSpan.FromMinutes(5);
        backend.Open.Remove("work");
        await model.PollAsync();
        time += TimeSpan.FromSeconds(5);
        model.Reopening.WindowsEnds();
        Assert.Equal(["work"], Noted(model));
        // Nothing that is seen while Windows ends changes it.
        await model.PollAsync();
        model.Reopening.Quits();
        Assert.Equal(["work"], Noted(model));
    }

    [Fact]
    public async Task Quitting_by_hand_forgets_them()
    {
        backend.Open.Add("work");
        var model = await Started(byWindows: false);
        Assert.Equal(["work"], Noted(model));
        model.Reopening.Quits();
        Assert.Empty(backend.LastOpen);
    }

    [Fact]
    public async Task One_that_needs_an_answer_or_fails_stays_closed_and_is_told()
    {
        await Before("work");
        // Opened by the person meanwhile.
        backend.Open.Add("new");
        backend.AsksFirst = "Sure?";
        var model = await Started();
        Assert.Empty(launched);
        Assert.Contains("work was open before Windows restarted. It stays closed, because", model.Message);
        await Before("work");
        (backend.AsksFirst, backend.Launching) = (null, _ => throw new GraftException("No."));
        model = await Started();
        Assert.Contains("before Windows restarted. No.", model.Message);
        // The next restart doesn't try it again.
        Assert.DoesNotContain("work", Noted(model));
    }

    [Fact]
    public async Task They_stay_noted_until_all_were_tried()
    {
        await Before("work", "new");
        IReadOnlyList<AccountLink> during = [];
        backend.Launching = a => { backend.Open.Add(a.Name); during = backend.LastOpen; };
        await Started();
        Assert.Equal(2, during.Count);
    }
}
