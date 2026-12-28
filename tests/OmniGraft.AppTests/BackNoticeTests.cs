using System.Xml.Linq;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Told once when an account can be used again, with a button that opens it.
public sealed class BackNoticeTests
{
    public BackNoticeTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private sealed class Popped(string tag, string xml, Action<string> answer) : IPopped
    {
        public string Tag { get; } = tag;
        public XElement Xml { get; } = XElement.Parse(xml);
        public Action<string> Answer { get; } = answer;
        public bool IsGone { get; private set; }
        public bool Update(IReadOnlyDictionary<string, string> now) => true;
        public void Dispose() => IsGone = true;
    }

    private static readonly DateTimeOffset Now = AppTests.Now;
    private readonly FakeBackend backend = new();
    private readonly Clock clock = new();
    private readonly List<string> plain = [], opened = [], all = [];
    private readonly List<Popped> popped = [];
    private readonly List<AccountRow?> shown = [];
    private bool canPop = true;

    private async Task<MainModel> Start(Action<Settings>? change = null)
    {
        change?.Invoke(backend.LoadSettings());
        backend.Launching = a => { lock (opened) opened.Add(a.Name); };
        var model = new MainModel(backend, () => clock.Now);
        var notice = new BackNotice(model, shown.Add, (tag, xml, answer) => { if (!canPop) return null; popped.Add(new(tag, xml, answer)); return popped[^1]; }, act => act());
        model.Alert += (title, text) => { all.Add($"{title}: {text}"); if (!notice.Offer(title, text, "")) plain.Add($"{title}: {text}"); };
        await model.LoadAsync();
        return model;
    }

    private static Limit Five(double left) => new("5-hour", left, Now.AddHours(3), TimeSpan.FromHours(5));
    private static Limit Week(double left) => new("Weekly", left, Now.AddDays(3), TimeSpan.FromDays(7));
    private static Limit One(double left) => new("Opus", left, Now.AddDays(3), TimeSpan.FromDays(7), true);

    private async Task<string[]> Read(MainModel model, params Limit[] limits)
    {
        all.Clear();
        backend.Limits["work"] = [.. limits];
        clock.Now += TimeSpan.FromMinutes(2);
        await model.RefreshOneAsync(model.Rows.Single(r => r.Name == "work"));
        return [.. all];
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); } }

    [Fact]
    public async Task It_waits_until_every_limit_that_stopped_it_has_room_and_tells_it_once()
    {
        var model = await Start();
        Assert.Equal(2, (await Read(model, Five(0), Week(0))).Length);
        Assert.Empty(await Read(model, Five(100), Week(0)));
        Assert.Equal("Claude account can be used again: work: 5-hour limit, 100% left. Weekly limit, 100% left.", Assert.Single(await Read(model, Five(100), Week(100))));
        Assert.Empty(await Read(model, Five(99), Week(100)));
    }

    /// An update that installs by itself would take it away unread.
    [Fact]
    public async Task While_it_is_there_the_model_knows()
    {
        var model = await Start();
        await Read(model, Five(0), Week(100));
        Assert.False(model.OffersAccount());
        await Read(model, Five(100), Week(100));
        Assert.Equal((true, true), (model.OffersAccount(), model.IsAtWork));
        await Read(model, Five(0), Week(100));
        Assert.Equal((false, false), (model.OffersAccount(), model.IsAtWork));
    }

    [Fact]
    public async Task Two_that_come_back_at_once_are_one_notification()
    {
        var model = await Start();
        await Read(model, Five(0), Week(0));
        Assert.Single(await Read(model, Five(100), Week(100)));
    }

    [Fact]
    public async Task A_limit_for_one_model_stops_nothing_and_is_told_by_its_name()
    {
        var model = await Start();
        await Read(model, Five(0), Week(50), One(0));
        var text = Assert.Single(await Read(model, Five(100), Week(50), One(0)));
        Assert.StartsWith("Claude account can be used again: work: 5-hour limit, 100% left. The ", text);
        Assert.EndsWith("limit is still used up.", text);
        Assert.StartsWith("Claude limit is back: work: ", Assert.Single(await Read(model, Five(90), Week(50), One(100))));
    }

    [Fact]
    public async Task A_group_of_models_is_not_held_up_by_another_one()
    {
        // As Antigravity gives them: each limit is for a group, and none for all.
        static Limit Of(string group, string name, double left) => new($"{group} {name}", left, Now.AddDays(3), TimeSpan.FromDays(7)) { Covers = group };
        var model = await Start();
        await Read(model, Of("Gemini", "5-hour", 0), Of("Gemini", "weekly", 0), Of("Claude", "weekly", 0));
        Assert.Empty(await Read(model, Of("Gemini", "5-hour", 100), Of("Gemini", "weekly", 0), Of("Claude", "weekly", 0)));
        var text = Assert.Single(await Read(model, Of("Gemini", "5-hour", 100), Of("Gemini", "weekly", 100), Of("Claude", "weekly", 0)));
        Assert.StartsWith("Claude limit is back: work: ", text);
        Assert.EndsWith("limit is still used up.", text);
        // It can be opened, and stays while one group can be used.
        Assert.False(Assert.Single(popped).IsGone);
        await Read(model, Of("Gemini", "5-hour", 0), Of("Gemini", "weekly", 100), Of("Claude", "weekly", 0));
        Assert.True(popped[0].IsGone);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task Nothing_is_told_when_it_is_off_or_the_app_is_muted(bool isOff, bool isMuted, bool isNever)
    {
        var model = await Start(s => { s.AlertWhenBack = !isOff; if (isNever) s.AlertBelow = 0; if (isMuted) s.MutedApps = [Provider.Claude]; });
        await Read(model, Five(0), Week(50));
        Assert.Empty(await Read(model, Five(100), Week(50)));
        Assert.Empty(popped);
    }

    [Fact]
    public async Task Time_alone_says_nothing_only_a_reading_does()
    {
        var model = await Start();
        await Read(model, Five(0), Week(50));
        all.Clear();
        clock.Now = Now.AddHours(4);
        model.TellHeld();
        var again = await Start();
        Assert.Empty(all);
        Assert.Single(await Read(again, new Limit("5-hour", 100, Now.AddHours(9), TimeSpan.FromHours(5)), Week(50)));
    }

    [Fact]
    public async Task Its_button_opens_the_account_and_a_click_beside_it_shows_it()
    {
        var model = await Start();
        await Read(model, Five(0), Week(50));
        await Read(model, Five(100), Week(50));
        var its = Assert.Single(popped);
        Assert.Equal("open", (string)its.Xml.Descendants("action").Single().Attribute("arguments")!);
        Assert.InRange(its.Tag.Length, 1, 16);
        its.Answer("");
        await Until(() => shown.Count == 1);
        Assert.Equal(("work", true), (shown[0]!.Name, its.IsGone));
        Assert.Empty(opened);
        its.Answer("open");
        await Until(() => opened.Count == 1);
        Assert.Equal("work", opened[0]);
    }

    [Fact]
    public async Task It_goes_when_the_account_is_used_up_again()
    {
        var model = await Start();
        await Read(model, Five(0), Week(50));
        await Read(model, Five(100), Week(50));
        Assert.False(popped[0].IsGone);
        await Read(model, Five(0), Week(50));
        Assert.True(popped[0].IsGone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Hidden_details_or_a_Windows_that_cannot_show_it_get_the_usual_one(bool hides)
    {
        canPop = hides;
        var model = await Start(s => s.HideDetails = hides);
        await Read(model, Five(0), Week(50));
        plain.Clear();
        await Read(model, Five(100), Week(50));
        Assert.Empty(popped);
        Assert.Single(plain);
    }

    private Task<MainModel> StartQuiet() => Start(s => (s.QuietAtNight, s.QuietFrom, s.QuietTo, s.AlertWhenUsedUp) = (true, 10 * 60 + 3, 11 * 60, false));

    [Theory]
    [InlineData(100, 50, true)]
    [InlineData(0, 50, false)]
    [InlineData(100, 0, false)]
    public async Task After_quiet_hours_it_is_told_only_while_it_is_true(double five, double week, bool isTold)
    {
        var model = await StartQuiet();
        await Read(model, Five(0), Week(50));
        plain.Clear();
        Assert.Empty(await Read(model, Five(100), Week(50)));
        Assert.Single(model.Settings.Held);
        await Read(model, Five(five), Week(week));
        clock.Now = Now.AddHours(1.1);
        model.TellHeld();
        // That the weekly limit is low by now is still told.
        Assert.Equal((isTold ? 1 : 0, isTold ? 1 : 0), (all.Count(t => t.Contains("can be used again")), popped.Count));
        Assert.Empty(model.Settings.Held);
        // What was missed can still be looked up.
        await Until(() => backend.Notices.Count(n => n.Title.Contains("can be used again")) == 1);
    }

    [Fact]
    public async Task What_was_held_back_goes_with_its_account_and_the_rest_is_told()
    {
        var model = await StartQuiet();
        await Read(model, Five(0), Week(50));
        await Read(model, Five(100), Week(50));
        model.HoldsBack("Another", "Its text.", keep: true);
        backend.Hidden = "work";
        await model.LoadAsync();
        clock.Now = Now.AddHours(1.1);
        model.TellHeld();
        var text = Assert.Single(all);
        Assert.StartsWith("Another: ", text);
        Assert.DoesNotContain("can be used again", text);
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(0, 0)]
    public async Task A_limit_for_one_model_that_is_used_up_again_is_not_told_as_back(double left, int count)
    {
        var model = await StartQuiet();
        await Read(model, Five(80), Week(50), One(0));
        await Read(model, Five(80), Week(50), One(100));
        Assert.Single(model.Settings.Held);
        await Read(model, Five(80), Week(50), One(left));
        clock.Now = Now.AddHours(1.1);
        model.TellHeld();
        Assert.Equal(count, all.Count);
    }

    [Theory]
    [InlineData(50, true)]
    [InlineData(0, false)]
    public async Task What_was_held_back_is_not_told_when_another_limit_stops_the_account_by_now(double week, bool isTold)
    {
        var model = await StartQuiet();
        await Read(model, Five(0), Week(50));
        await Read(model, Five(100), Week(50));
        Assert.Single(model.Settings.Held);
        // The 5-hour limit isn't in every answer. Nothing else is told beside it.
        model.Settings.AlertBelow = 0;
        await Read(model, Week(week));
        clock.Now = Now.AddHours(1.1);
        var opens = new List<AccountLink?>();
        model.Alert += (title, _) => { if (title.Contains("can be used again")) opens.Add(model.AlertOpens); };
        model.TellHeld();
        Assert.Equal(isTold ? 1 : 0, opens.Count(o => o is not null));
        Assert.Equal(isTold ? 1 : 0, opens.Count);
    }

    [Fact]
    public async Task A_hidden_limit_that_was_used_up_last_week_holds_nothing_up()
    {
        var model = await Start();
        await Read(model, Five(0), Week(0));
        model.Settings.Limits = [new(Provider.Claude, "Weekly", Hidden: true)];
        var next = new Limit("Weekly", 3, Now.AddDays(10), TimeSpan.FromDays(7));
        await Read(model, Five(0), next);
        Assert.StartsWith("Claude account can be used again: work: 5-hour limit", Assert.Single(await Read(model, Five(100), next)));
    }

    [Fact]
    public async Task The_program_of_the_person_still_hears_of_each_limit()
    {
        var model = await Start(s => (s.RunsCommand, s.CommandProgram) = (true, @"X:\light.exe"));
        await Read(model, Five(0), Week(0));
        await Read(model, Five(100), Week(100));
        await Until(() => backend.LimitEvents.Count == 4);
        Assert.Equal(["5-hour", "Weekly"], backend.LimitEvents.Where(e => e.Kind == LimitEvent.Back).Select(e => e.Limit));
        Assert.Equal(1, backend.Notices.Count(n => n.Title.Contains("can be used again")));
    }
}
