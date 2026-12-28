using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// A window that was left behind those of other programs.
public sealed partial class QuietUpdateTests
{
    private readonly LeftWindow leftWindow = new() { Above = [new(7, 8)] };
    private Func<bool> isLeft = () => true;

    private async Task<MainModel> StartLeft(Action<Settings>? choose = null)
    {
        hasWindow = true;
        var model = await Start(choose);
        model.LeftWindow = () => isLeft() ? leftWindow : null;
        return model;
    }

    [Fact]
    public async Task Left_behind_others_for_an_hour_it_installs_and_comes_back_there()
    {
        var model = await StartLeft();
        await Pass(model, MainModel.LeftLooks);
        Assert.Equal((0, null), (ends, backend.Kept));
        await Pass(model, 1);
        Assert.Equal((1, true, false, false, true), (ends, backend.Installing, backend.CameBackWithWindow, backend.CameBackMinimized, backend.CameBackBehind));
        Assert.Same(leftWindow, backend.Kept);
        Assert.Empty(told);
    }

    [Fact]
    public async Task A_window_that_can_be_seen_or_is_used_begins_the_hour_anew()
    {
        var model = await StartLeft();
        await Pass(model, 59);
        isLeft = () => false;
        await Pass(model, 1);
        isLeft = () => true;
        await Pass(model, 60);
        Assert.Equal(0, ends);
        // Between two looks.
        model.WasUsed();
        await Pass(model, 60);
        Assert.Equal(0, ends);
        await Pass(model, 1);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task A_night_in_which_the_PC_slept_does_not_count()
    {
        var model = await StartLeft();
        await Pass(model, 3);
        time = time.AddHours(9);
        await Pass(model, 5);
        Assert.Equal(0, ends);
    }

    [Theory]
    [InlineData("work")]
    [InlineData("a command")]
    [InlineData("not kept")]
    [InlineData("not chosen")]
    public async Task Left_behind_it_waits_for_all_that_holds_it_otherwise(string what)
    {
        var model = await StartLeft(s => { if (what == "not chosen") s.InstallUpdates = false; });
        if (what == "work") model.AllRows.First().Busy = true;
        if (what == "a command") backend.InUse = () => true;
        if (what == "not kept") backend.CanKeep = false;
        await Pass(model, 200);
        Assert.Equal((0, false, "", ""), (ends, backend.Installing, model.Settings.QuietTried, model.Settings.Installing));
        if (what != "not kept") return;
        // Tried again later, as nothing was wrong with the version.
        backend.CanKeep = true;
        await Pass(model, 16);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task Closed_after_it_was_left_behind_it_waits_like_any_closed_one()
    {
        var model = await StartLeft();
        await Pass(model, 58);
        hasWindow = false;
        await Pass(model, 5);
        Assert.Equal(0, ends);
        await Pass(model, 1);
        Assert.Equal((1, false), (ends, backend.CameBackBehind));
    }

    [Fact]
    public async Task Used_while_the_last_questions_are_asked_it_stays()
    {
        var model = await StartLeft();
        var looks = 0;
        await Pass(model, 60);
        // Left when the minute begins, and in use when everything else is known.
        isLeft = () => ++looks < 3;
        await Pass(model, 1);
        Assert.True(looks >= 3);
        Assert.Equal((0, null), (ends, backend.Kept));
    }

    [Fact]
    public async Task What_was_kept_goes_when_the_installation_fails()
    {
        var model = await StartLeft();
        backend.InstallProblem = new System.IO.IOException("The disk is full.");
        await Pass(model, 61);
        Assert.True(backend.CameBackBehind);
        Assert.Equal((0, null), (ends, backend.Kept));
    }

    [Fact]
    public async Task A_window_that_nobody_touched_does_not_make_it_forget_what_a_notification_left_out()
    {
        var model = await StartLeft();
        model.Withhold("Claude has finished", "Send the report");
        isLeft = () => false;
        await Pass(model, 1);
        isLeft = () => true;
        await Pass(model, 100);
        Assert.Equal(0, ends);
        model.WasUsed();
        await Pass(model, 61);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task A_screen_that_goes_or_changes_begins_the_hour_anew()
    {
        var model = await StartLeft();
        await Pass(model, 59);
        model.LookAtScreens();
        await Pass(model, 60);
        Assert.Equal(0, ends);
        await Pass(model, 1);
        Assert.Equal(1, ends);
    }

    [Theory]
    [InlineData("never")]
    [InlineData("while it is installed")]
    [InlineData("while it ends")]
    public async Task Somebody_who_comes_back_in_the_last_moment_has_it_in_front(string when)
    {
        var isBack = false;
        var model = await StartLeft();
        model.IsBack = () => isBack;
        backend.Preparing = () => isBack = when == "while it is installed";
        await Pass(model, 61);
        Assert.Equal((1, when == "while it is installed"), (ends, backend.CameBackWithWindow));
        isBack = when == "while it ends";
        model.LookWhoIsBack();
        Assert.Equal(when != "never", backend.CameBackWithWindow);
        // What was open and looked for in it comes back either way.
        Assert.Same(leftWindow, backend.Kept);
    }

    /// Nothing is promised that can't happen, such as with text in the window that isn't saved.
    [Theory]
    [InlineData(false, "waits until its window is closed or minimized")]
    [InlineData(true, "waits until its window is minimized")]
    public async Task What_the_window_holds_back_is_not_said_to_end_by_itself(bool quits, string hint)
    {
        var model = await StartLeft(s => s.QuitOnClose = quits);
        var canBeLeft = false;
        (model.ShowsWindow, model.CanBeLeft) = (() => true, () => canBeLeft);
        await Pass(model, 1);
        Assert.Equal("OmniGraft 9.0.0 " + hint, model.UpdateHint);
        canBeLeft = true;
        await Pass(model, 1);
        Assert.EndsWith("minimized or long out of sight", model.UpdateHint);
    }

    /// Windows takes the notification away with the program. The next account that comes back doesn't make it wait for longer.
    [Fact]
    public async Task An_offer_to_open_an_account_is_waited_for_at_most_a_day()
    {
        var model = await Start();
        var isThere = true;
        model.OffersAccount = () => isThere;
        model.NoteOffer();
        for (var i = 0; i < 23; i++) { await Pass(model, 60); model.NoteOffer(); }
        Assert.Equal(0, ends);
        await Pass(model, 61);
        Assert.Equal(1, ends);
    }

    [Fact]
    public async Task An_offer_that_was_taken_holds_nothing_back()
    {
        var model = await Start();
        var isThere = true;
        model.OffersAccount = () => isThere;
        model.NoteOffer();
        await Pass(model, 30);
        Assert.Equal(0, ends);
        isThere = false;
        await Pass(model, 20);
        Assert.Equal(1, ends);
    }
}
