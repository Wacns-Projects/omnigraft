using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Whose the sign-ins of Claude are, and the limits of the second one. Three entries: the default one, "work" and "new".
public sealed class ClaudeSignInsTests
{
    [Fact]
    public void Only_a_Claude_that_nobody_signed_in_to_is_asked_about()
    {
        var account = new Account { Provider = Provider.Claude, Name = "work", DataDir = @"C:\none", HomeDir = @"C:\none" };
        Assert.Contains("code Claude emails you", SignIn.Question(account, new(false, null)));
        Assert.NotNull(SignIn.Question(account, new(true, null) { OutOfApp = true }));
        Assert.Null(SignIn.Question(account, new(true, null)));
        Assert.Null(SignIn.Question(account, null));
        Assert.Null(SignIn.Question(Account.Default(Provider.Claude), new(false, null)));
        Assert.Null(SignIn.Question(account with { Provider = Provider.ChatGpt }, new(false, null)));
    }

    [Fact]
    public async Task Every_app_says_whether_it_is_signed_in()
    {
        var backend = new FakeBackend { Antigravity = true, HasChatGpt = true, OnlyThese = [Account.Default(Provider.Claude), Account.Default(Provider.ChatGpt), Account.Default(Provider.Antigravity)] };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync(true);
        string Of(Provider app, bool? isIn, string? email = null)
        {
            var row = model.AllRows.First(r => r.Provider == app && !r.Account.LimitsOnly);
            row.SignIn = new(isIn, email) { Accounts = app == Provider.Claude ? new(SavedLogin.None, SavedLogin.None) : null };
            return ClaudeSignIns.States(row, [.. model.AllRows]);
        }
        Assert.Equal("Claude app: not signed in\nClaude Code: not signed in", Of(Provider.Claude, false));
        Assert.Equal("", Of(Provider.Claude, null));
        Assert.Equal("ChatGPT app and Codex: signed in, me@example.com", Of(Provider.ChatGpt, true, "me@example.com"));
        Assert.Equal("ChatGPT app and Codex: not signed in", Of(Provider.ChatGpt, false));
        Assert.StartsWith("Antigravity: signed in\n", Of(Provider.Antigravity, true));
        Assert.Equal("", Of(Provider.Antigravity, null));
    }

    public ClaudeSignInsTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly ClaudeOwner Me = new("me@example.com", "me@example.com's Organization") { Who = "me", OrganisationMark = "mine" }, Boss = new("boss@work.example", "Studio") { Who = "boss", OrganisationMark = "studio" };
    private readonly Clock clock = new();
    private readonly FakeBackend backend = new() { EveryoneSignedIn = true, Left = 50 };

    /// The app belongs to the boss and Claude Code to me.
    private async Task<(MainModel Model, AccountRow Work)> Loaded(bool read = true)
    {
        backend.Claudes["work"] = new(new("boss", "a"), new(null, "b"));
        backend.Sources["work"] = LimitSource.App;
        backend.Both.TryAdd("work", new(SavedLogin.Works, SavedLogin.Works) { AppWho = "boss", AppOrganisation = "studio", Organisations = 1, Owner = Me });
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        if (read) await model.RefreshAsync();
        return (model, model.Rows.Single(r => r.Name == "work" && r.Provider == Provider.Claude));
    }

    [Fact]
    public async Task Two_people_have_their_limits_apart_and_only_in_the_details()
    {
        var (model, work) = await Loaded();
        Assert.Equal(["work command"], backend.OtherReads);
        Assert.Equal(("The Claude app", "Claude Code: me@example.com", ""), (work.FirstTitle, work.SecondTitle, work.SecondNote));
        Assert.Equal(80, Assert.Single(work.SecondLimits).Remaining);
        // Everything else goes by the entry's own.
        Assert.Equal((50, 2, ""), (work.LowestLeft, work.Limits.Count, work.UsesText));
        await model.Saved;
        Assert.Equal(2, backend.Figures[MainModel.Key(work.Account)].Limits.Count);
        Assert.Equal("Claude app: signed in\nClaude Code: signed in, me@example.com", work.SignInStates);
        Assert.Equal(("", ""), (work.IdentityAlone, work.ReadWithAlone));
    }

    [Fact]
    public async Task Nobody_is_asked_twice_when_it_isnt_certain_that_they_differ()
    {
        backend.Both["work"] = new(SavedLogin.Works, SavedLogin.Works) { AppWho = "me", AppOrganisation = "mine", Owner = Me };
        var (_, work) = await Loaded();
        Assert.Empty(backend.OtherReads);
        Assert.Equal(("", "", 0), (work.FirstTitle, work.SecondTitle, work.SecondLimits.Count));
        Assert.Equal("Claude app: signed in, me@example.com\nClaude Code: signed in, me@example.com", work.SignInStates);
        Assert.StartsWith("Also signed in: Claude Code, with the same account.", work.UsesText);
    }

    [Fact]
    public async Task The_figures_of_another_entry_with_that_account_are_used()
    {
        backend.Claudes["default"] = new(new("me", "c"), null);
        backend.Sources["default"] = LimitSource.App;
        backend.Limits["default"] = [new("5-hour", 25, AppTests.Now.AddHours(3))];
        var (model, work) = await Loaded();
        // Whichever is read first.
        backend.OtherReads.Clear();
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Empty(backend.OtherReads);
        Assert.Equal((25, "Same account as “Default”."), (Assert.Single(work.SecondLimits).Remaining, work.SecondNote));
    }

    [Fact]
    public async Task A_failure_is_said_there_and_the_entrys_own_figures_stay_good()
    {
        var (model, work) = await Loaded();
        backend.OtherAnswer = () => throw new GraftException("Claude Code's saved login has expired.");
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Equal((false, "Claude Code's saved login has expired.", 1), (work.UsageFailed, work.SecondNote, work.SecondLimits.Count));
        // Too soon is no failure.
        backend.OtherAnswer = () => throw new TooSoonException("Wait.", clock.Now);
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Equal("Claude Code's saved login has expired.", work.SecondNote);
        backend.OtherAnswer = () => throw new BusyException("Busy.", TimeSpan.FromMinutes(30));
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Equal(clock.Now.AddMinutes(30), work.WaitUntil);
    }

    [Fact]
    public async Task Figures_of_somebody_who_signed_out_go_at_once()
    {
        var (model, work) = await Loaded();
        backend.Both["work"] = backend.Both["work"] with { Owner = Boss with { Who = "third", Email = "third@example.com" } };
        backend.OtherAnswer = () => throw new GraftException("Down.");
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Empty(work.SecondLimits);
        Assert.Equal("Claude Code: third@example.com, organization “Studio”", work.SecondTitle);
        backend.Both["work"] = new(SavedLogin.Works, SavedLogin.None) { AppWho = "boss" };
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Equal(("", "", "Claude app: signed in\nClaude Code: not signed in"), (work.SecondTitle, work.SecondNote, work.SignInStates));
    }

    [Fact]
    public async Task An_organisation_is_named_only_when_a_file_does()
    {
        backend.Both["work"] = new(SavedLogin.RanOut, SavedLogin.None) { AppWho = "somebody", AppOrganisation = "studio", Organisations = 2 };
        backend.Both["default"] = new(SavedLogin.Works, SavedLogin.None) { AppWho = "other", AppOrganisation = "studio", Organisations = 1 };
        var (model, work) = await Loaded();
        Assert.Equal(["Claude app: signed in, same organization as “Default”", "The app has sign-ins for 2 organizations. Choose the one it uses in Claude’s own menu.", "Claude Code: not signed in", "The app’s saved key has run out. Opening Claude renews it."], work.SignInStates.Split('\n'));
        // Claude Code of another entry knows its name.
        backend.Both["new"] = new(SavedLogin.None, SavedLogin.Works) { Owner = Boss };
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.StartsWith("Claude app: signed in, organization “Studio”\n", work.SignInStates);
        backend.Both["work"] = new(SavedLogin.Unreadable, SavedLogin.Works);
        clock.Now += TimeSpan.FromMinutes(20);
        await model.RefreshAsync();
        Assert.Equal("Claude app: its saved sign-in can’t be read\nClaude Code: signed in", work.SignInStates);
    }

    [Fact]
    public async Task Turned_off_checks_ask_nothing()
    {
        backend.PausedWork = true;
        var (_, work) = await Loaded();
        Assert.Empty(backend.OtherReads);
        Assert.Equal("", work.SecondTitle);
    }
}
