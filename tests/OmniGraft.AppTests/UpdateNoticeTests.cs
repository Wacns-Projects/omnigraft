using System.Drawing;
using System.Xml.Linq;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The notification about an update with its buttons, and the dot by the clock.
public sealed class UpdateNoticeTests
{
    public UpdateNoticeTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private sealed class Popped(string xml, Action<string> answer, IReadOnlyDictionary<string, string>? values) : IPopped
    {
        public XElement Xml { get; } = XElement.Parse(xml);
        public Action<string> Answer { get; } = answer;
        public List<string> Percents { get; } = values is null ? [] : [values["percent"]];
        public bool IsGone { get; private set; }
        public IEnumerable<string> Buttons => Xml.Descendants("action").Select(a => (string)a.Attribute("arguments")!);
        public bool Update(IReadOnlyDictionary<string, string> now) { Percents.Add(now["percent"]); return true; }
        public void Dispose() => IsGone = true;
    }

    private readonly FakeBackend backend = new() { NewVersion = "9.0.0" };
    private readonly List<Popped> popped = [];
    private readonly List<string> plain = [], balloons = [];
    private DateTimeOffset time = AppTests.Now;
    private int shows, ends;
    private bool canPop = true, seesIt;

    private async Task<MainModel> Start(bool downloads = true, Action<MainModel>? choose = null)
    {
        backend.LoadSettings().DownloadUpdates = downloads;
        var model = new MainModel(backend, () => time) { HasWindow = () => false };
        choose?.Invoke(model);
        var notice = new UpdateNotice(model, () => shows++, (xml, answer, values) => { if (!canPop) return null; popped.Add(new(xml, answer, values)); return popped[^1]; }, act => act()) { SeesIt = () => seesIt };
        model.Alert += (title, text) => { if (!notice.Offer(title, text, "")) plain.Add(title); };
        model.ReadyToUpdate += () => ends++;
        // As in the running app: said by the clock unless the window is open.
        model.UpdateAnswered += () => { if (shows == 0 && model.UpdateStatus.Length > 0 && model.UpdateStatus != model.UpdateOffer) balloons.Add(model.UpdateStatus); };
        await model.LoadAsync();
        await model.CheckForUpdateAsync();
        return model;
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(5); } }

    [Fact]
    public async Task Install_restarts_and_comes_back_without_a_window()
    {
        var model = await Start();
        Assert.Equal(["install", "later"], Assert.Single(popped).Buttons);
        Assert.Contains("OmniGraft 9.0.0 is ready", popped[0].Xml.Value);
        popped[0].Answer("install");
        await Until(() => ends == 1);
        Assert.Equal((true, false, 0, 1), (popped[0].IsGone, backend.CameBackWithWindow, shows, popped.Count));
        Assert.Equal("", model.Settings.QuietTried);
    }

    [Fact]
    public async Task A_download_that_it_begins_shows_its_progress_and_can_be_cancelled()
    {
        backend.DownloadEnds = new();
        var model = await Start(downloads: false);
        popped[0].Answer("install");
        await Until(() => popped.Count == 2 && popped[1].Percents.Contains("40%"));
        Assert.Equal(["cancel"], popped[1].Buttons);
        Assert.Single(popped[1].Xml.Descendants("progress"));
        popped[1].Answer("cancel");
        Assert.True(popped[1].IsGone);
        await Until(() => model.CanUpdate);
        Assert.Equal((0, true), (ends, model.OffersInstall));
    }

    [Fact]
    public async Task Later_asks_again_the_next_day()
    {
        var model = await Start();
        popped[0].Answer("later");
        Assert.True(popped[0].IsGone && model.UpdateWaits);
        time = time.AddHours(23);
        model.RemindOfUpdate();
        Assert.Single(popped);
        time = time.AddHours(1);
        model.RemindOfUpdate();
        model.RemindOfUpdate();
        Assert.Equal((2, 0), (popped.Count, ends));
    }

    [Fact]
    public async Task Another_version_than_the_one_it_named_is_never_installed()
    {
        var model = await Start();
        var old = popped[0];
        backend.NewVersion = "9.1.0";
        time = time.AddHours(13);
        await model.CheckForUpdateAsync();
        Assert.True(old.IsGone);
        old.Answer("install");
        await Until(() => shows == 1);
        Assert.Equal(0, ends);
    }

    [Fact]
    public async Task Skipping_the_version_takes_it_away()
    {
        var model = await Start();
        model.SkipUpdate();
        Assert.True(popped[0].IsGone);
        Assert.Equal((false, ""), (model.UpdateWaits, model.UpdateHint));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_details_are_hidden_or_Windows_cannot_it_is_told_as_before(bool hides)
    {
        canPop = hides;
        await Start(choose: m => m.HideDetails = hides);
        Assert.Empty(popped);
        Assert.Equal(["OmniGraft 9.0.0 is ready"], plain);
    }

    [Fact]
    public async Task In_quiet_hours_it_waits_and_still_has_its_buttons()
    {
        var model = await Start(choose: m => { (m.QuietAtNight, m.QuietFrom, m.QuietTo) = (true, 0, 0); var at = time.TimeOfDay.TotalMinutes; (m.QuietFrom, m.QuietTo) = ((int)at / 30 * 30, ((int)at / 30 * 30 + 60) % 1440); });
        Assert.Empty(popped);
        time = time.AddHours(2);
        model.TellHeld();
        Assert.Equal(["install", "later"], Assert.Single(popped).Buttons);
    }

    [Fact]
    public async Task The_first_icon_has_a_dot_and_says_why()
    {
        var model = await Start();
        Assert.Equal([true], model.TrayIcons.Take(1).Select(i => i.HasDot));
        Assert.DoesNotContain(model.TrayIcons.Skip(1), i => i.HasDot);
        Assert.StartsWith("OmniGraft 9.0.0 is waiting to be installed", Tray.Hint([], "", "", model.UpdateHint));
        Assert.StartsWith("OmniGraft 9.0.0 is waiting", Tray.Hint(model.TrayIcons[0] with { Words = "Work: 5% left" }, "", model.UpdateHint));
        Assert.InRange(Tray.Hint([], new string('x', 200), new string('y', 100), model.UpdateHint).Length, 10, 127);
        model.SkipUpdate();
        Assert.False(model.TrayIcons[0].HasDot);
        Assert.Equal("OmniGraft", Tray.Hint([], "", "", model.UpdateHint));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void The_dot_is_apart_from_what_is_under_it_also_in_one_colour(int size)
    {
        var ink = new TrayInk(Color.White, Color.White, Color.Black);
        foreach (var style in Enum.GetValues<TrayStyle>())
        {
            var icon = new TrayIcon(style, "W", 88, false, "", null);
            using var with = TrayPicture.Paint(icon with { HasDot = true }, ink, new(size, size));
            var dot = Math.Max(5, size * 5 / 16);
            // A ring has it on the left.
            int X(int fromEdge) => style == TrayStyle.Ring ? fromEdge : size - 1 - fromEdge;
            Assert.InRange(with.GetPixel(X(dot / 2), dot / 2).A, 250, 255);
            // The gap below and beside it.
            Assert.InRange(with.GetPixel(X(dot / 2), dot).A, 0, 120);
            Assert.InRange(with.GetPixel(X(dot), dot / 2).A, 0, 120);
        }
    }

    [Theory]
    [InlineData(16, 1)]
    [InlineData(16, 6)]
    [InlineData(20, 3)]
    [InlineData(24, 6)]
    [InlineData(32, 6)]
    public void The_dot_leaves_a_low_figure_to_be_seen(int size, int shown)
    {
        TrayInk ink = new(Color.White, Color.Red, Color.Black) { News = Color.Blue };
        foreach (var style in new[] { TrayStyle.Bar, TrayStyle.Ring })
        {
            int Red(bool hasDot)
            {
                using var its = TrayPicture.Paint(new(style, "W", shown, true, "", null) { HasDot = hasDot }, ink, new(size, size));
                return Enumerable.Range(0, size * size).Count(i => its.GetPixel(i % size, i / size) is { A: > 128, R: > 128, G: < 100, B: < 100 });
            }
            var all = Red(false);
            Assert.True(all > 0 && Red(true) >= all * 0.6, $"{style}: {Red(true)} of {all}");
        }
    }

    [Theory]
    [InlineData("checking")]
    [InlineData("downloading")]
    [InlineData("waiting for accounts")]
    [InlineData("a check of its own")]
    public async Task Cancel_holds_for_all_that_the_press_began(string during)
    {
        if (during == "downloading") backend.DownloadEnds = new();
        var model = await Start(downloads: false);
        var several = typeof(SeveralWork).GetProperty(nameof(SeveralWork.IsIdle))!;
        if (during is "checking" or "a check of its own") backend.CheckAnswer = new();
        if (during == "waiting for accounts") several.SetValue(model.Several, false);
        Task? own = null;
        if (during == "a check of its own") { time = time.AddHours(13); own = model.CheckForUpdateAsync(asked: true); }
        popped[0].Answer("install");
        await Until(() => popped.Count == 2);
        if (during == "downloading") await Until(() => popped[1].Percents.Contains("40%"));
        if (during == "waiting for accounts") await Until(() => model.UpdateStatus.Contains("restarts when that is done"));
        popped[1].Answer("cancel");
        backend.CheckAnswer?.SetResult("9.0.0");
        backend.DownloadEnds?.TrySetResult();
        if (own is not null) await own;
        await Until(() => popped[1].IsGone);
        if (during == "waiting for accounts") several.SetValue(model.Several, true);
        await Task.Delay(300);
        Assert.Equal((0, false, true), (ends, backend.Installing, model.OffersInstall && model.CanUpdate));
        Assert.StartsWith("Download cancelled.", model.UpdateStatus);
        Assert.Equal("", model.Settings.Installing);
        // It can be asked for again.
        (backend.CheckAnswer, backend.DownloadEnds) = (null, null);
        await model.UpdateAsync();
        Assert.Equal(1, ends);
    }

    /// Staying offline stopped the download, and then the person did too.
    [Fact]
    public async Task Cancel_holds_also_for_a_download_that_was_just_made_to_wait()
    {
        (backend.DownloadEnds, backend.IgnoresCancel) = (new(), true);
        var model = await Start(downloads: false);
        popped[0].Answer("install");
        await Until(() => popped.Count == 2 && popped[1].Percents.Contains("40%"));
        model.StaysOffline = true;
        popped[1].Answer("cancel");
        var held = backend.DownloadEnds;
        backend.DownloadEnds = null;
        held.SetResult();
        await Until(() => model.CanUpdate);
        Assert.StartsWith("Download cancelled.", model.UpdateStatus);
        model.StaysOffline = false;
        await Task.Delay(300);
        Assert.Equal((1, 0, false), (backend.Downloads, ends, model.UpdateIsReady));
    }

    [Fact]
    public async Task Offline_nobody_is_reminded_of_what_cannot_be_downloaded_and_a_press_says_why()
    {
        var model = await Start(downloads: false);
        model.StaysOffline = true;
        // As the real one answers.
        backend.CheckAnswer = new();
        backend.CheckAnswer.SetException(new NoConnectionException(InternetChoice.IsOffline));
        popped[0].Answer("install");
        await Until(() => model.CanUpdate && balloons.Count > 0);
        // No progress of a download that doesn't begin.
        Assert.Single(popped);
        Assert.Contains("set to stay offline", Assert.Single(balloons));
        model.RemindLater();
        time = time.AddHours(25);
        model.RemindOfUpdate();
        Assert.Single(popped);
        (backend.CheckAnswer, model.StaysOffline) = (null, false);
        await Until(() => model.CanUpdate);
        model.RemindOfUpdate();
        Assert.Equal(2, popped.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Later_holds_over_a_restart_for_that_version(bool downloads)
    {
        await Start(downloads);
        popped[0].Answer("later");
        time = time.AddHours(1);
        // Also when it is there by now.
        var next = await Start();
        Assert.True(popped.Count == 1 && next.UpdateWaits);
        time = time.AddHours(13);
        await next.CheckForUpdateAsync();
        Assert.Single(popped);
        time = time.AddHours(10);
        next.RemindOfUpdate();
        next.RemindOfUpdate();
        Assert.Equal(2, popped.Count);
        // Without another Later, each start tells of it as before.
        await Start();
        Assert.Equal(3, popped.Count);
    }

    [Fact]
    public async Task Later_is_only_for_the_version_it_was_said_of()
    {
        await Start();
        popped[0].Answer("later");
        backend.NewVersion = "9.1.0";
        var next = await Start();
        Assert.Contains("OmniGraft 9.1.0", popped[^1].Xml.Value);
        Assert.Equal((2, ""), (popped.Count, next.Settings.RemindOf));
        popped[^1].Answer("later");
        next.SkipUpdate();
        Assert.Equal("", next.Settings.RemindOf);
        // A clock that was wrong keeps nobody waiting.
        (next.Settings.RemindOf, next.Settings.RemindSince, next.Settings.SkippedVersion) = ("9.1.0", time.AddYears(1), "");
        await Start();
        Assert.Equal(3, popped.Count);
    }

    [Theory]
    [InlineData("9.1.0", "is out by now")]
    [InlineData(null, "is the newest version")]
    public async Task When_the_press_finds_another_version_or_none_the_window_says_so(string? now, string expected)
    {
        var model = await Start();
        backend.NewVersion = now;
        popped[0].Answer("install");
        await Until(() => shows > 0 && model.CanUpdate);
        Assert.Contains(expected, model.UpdateStatus);
        Assert.Equal((1, 0), (shows, ends));
        // Not said twice.
        Assert.Empty(balloons);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nothing_pops_up_while_the_window_in_front_shows_the_update(bool hides)
    {
        seesIt = true;
        var model = await Start(choose: m => m.HideDetails = hides);
        Assert.True(popped.Count + plain.Count == 0 && model.UpdateWaits);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(28)]
    [InlineData(32)]
    public void The_dot_touches_no_letter_and_no_digit(int size)
    {
        TrayInk ink = new(Color.White, Color.White, Color.Black) { News = Color.Blue };
        foreach (var style in Enum.GetValues<TrayStyle>())
        foreach (var (mark, shown) in new (string, double?)[] { ("P", 60), ("O", 60), ("R", 60), ("Q", 60), ("B", 60), ("W", 60), ("P", null), ("R", null), ("W", null), ("", 8), ("", 100), ("", 0) })
        {
            if (mark.Length == 0 && style != TrayStyle.Number) continue;
            var icon = new TrayIcon(style, mark, shown, false, "", null) { HasDot = true };
            using var before = TrayPicture.Beside(icon, ink, new(size, size));
            using var after = TrayPicture.Paint(icon, ink, new(size, size));
            var (dot, gap) = (Math.Max(5, size * 5 / 16), Math.Max(1, size / 16));
            var isRing = style == TrayStyle.Ring && shown is not null;
            var changed = Enumerable.Range(0, size * size).Select(i => (X: i % size, Y: i / size)).Where(p => before.GetPixel(p.X, p.Y).A > 0 && before.GetPixel(p.X, p.Y) != after.GetPixel(p.X, p.Y)
                // The line around may give way, as the letter is what is read.
                && !(isRing && !IsInside(p.X, p.Y))).ToList();
            Assert.True(changed.Count == 0, $"{style} {mark}{shown} at {size}: {string.Join(" ", changed)}");
            bool IsInside(int x, int y) { var middle = size - size * 7 / 8 / 2.0; return Math.Sqrt(Math.Pow(x + 0.5 - middle, 2) + Math.Pow(y + 0.5 - middle, 2)) < size * 7 / 8 * 0.33; }
        }
    }
}
