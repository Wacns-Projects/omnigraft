using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The closer look at one limit, under the list of limits.</summary>
public sealed partial class TokensWindowTests
{
    private static readonly DateTimeOffset LookNow = new(2030, 5, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly Account Looked = Account.Default(Provider.ChatGpt);

    /// Weeks with 40 percent used over as many hours, by eight projects in turn.
    private static LimitCase Weeks(int weeks, params Account[] with)
    {
        var read = new List<LimitReading>();
        for (var week = -weeks; week <= 0; week++)
            for (var hour = 0; hour <= (week == 0 ? 47 : 166); hour++)
                read.Add(new(LookNow.AddDays(week * 7 - 2).AddHours(hour), "Weekly", 100 - Math.Min(hour, 40), LookNow.AddDays(week * 7 + 5), null, "A"));
        var limit = new Limit("Weekly", 60, LookNow.AddDays(5), TimeSpan.FromDays(7));
        return new(Looked, limit, LookNow, [limit], [.. (with.Length > 0 ? with : [Looked]).Select(a => new LimitEntry(a, null, "A", null, null, read))], [], true);
    }

    private static TokenCount WeeksOfUse(int weeks, Func<int, double> tokens) => new((from week in Enumerable.Range(-weeks, weeks + 1) from hour in Enumerable.Range(1, 40)
        select new TokenUse(LookNow.AddDays(week * 7 - 2).AddHours(hour).AddMinutes(-20), "gpt-6-sol", $@"C:\work\project{Math.Min(hour, 8)}", $"{week}-{hour % 3}", 0, 0, 0, 0, (long)tokens(week))).ToList(), DateTimeOffset.MinValue);

    private static (TokensModel Model, Func<int> Asked) Looks(LimitCase story, TokenCount count, Func<IReadOnlyList<WindowStart>>? windows = null, Account[]? others = null)
    {
        var (backend, asked) = (new FakeBackend(), 0);
        backend.Tokens[Looked.Name] = count.Uses.ToList();
        var model = new TokensModel(backend, () => [Looked, .. others ?? []], () => LookNow, default, windows ?? (() => [new(Looked, "Weekly", LookNow.AddDays(-2), LookNow.AddDays(5))]))
        {
            Story = (_, label) => { asked++; return Task.FromResult<LimitCase?>(label == "Weekly" ? story : null); },
        };
        return (model, () => asked);
    }

    private static async Task<LimitLook> LookAt(TokensModel model)
    {
        await model.CountAsync();
        await model.Showing;
        model.LookAt = model.LookChoices[1].Key;
        await model.Looking;
        return model.Look!;
    }

    [Fact]
    public void Nothing_is_looked_up_until_a_limit_is_chosen() => OnWindowThread(async () =>
    {
        var (model, asked) = Looks(Weeks(6), WeeksOfUse(6, _ => 5_000));
        await model.CountAsync();
        await model.Showing;
        Assert.Equal((true, false, "", 0), (model.HasLooks, model.HasLook, model.LookAt, asked()));
        Assert.Equal(["Choose a limit", "ChatGPT: Default, Weekly"], model.LookChoices.Select(c => c.Value));
        await LookAt(model);
        Assert.True(model.HasLook);
        model.LookAt = "";
        await model.Looking;
        Assert.False(model.HasLook);
        // Without a source of the past there is nothing to look at.
        Assert.False(new TokensModel(new FakeBackend(), () => [Looked], () => LookNow, default).HasLooks);
    });

    [Fact]
    public void It_says_who_used_the_limit_what_one_percent_buys_and_how_full_it_was() => OnWindowThread(async () =>
    {
        var (model, _) = Looks(Weeks(6), WeeksOfUse(6, _ => 5_000));
        var look = await LookAt(model);
        Assert.Equal([("project8", "83%", 82.5), ("project1", "3%", 2.5), ("project2", "3%", 2.5), ("project3", "3%", 2.5), ("project4", "3%", 2.5), ("3 others", "8%", 7.5)],
            look.Projects.Select(p => (p.Name, p.Percent, Math.Round(p.Share, 6))));
        Assert.StartsWith("Shares of the estimated API price counted on this PC since the last reset, not of the limit.", look.UsedNote);
        Assert.Same(look.Projects, model.LookParts);
        model.LookByChat = true;
        Assert.Equal((3, look.Chats), (model.LookParts.Count, model.LookParts));
        Assert.Equal(("About 5 K", "Mostly 5 K to 5 K", ""), (look.Tokens, look.TokensRange, look.Change));
        Assert.Equal(("About $0.05", "Mostly $0.05 to $0.05"), (look.Cost, look.CostRange));
        Assert.StartsWith("An estimate from 7 windows since ", look.WorthNote);
        Assert.Equal("None of 6 windows were used up. In half of them, 40% or more was used, and 40% in the fullest.", look.PastText);
        Assert.Equal((6, 0.4), (look.Windows.Count, look.Windows[0].Height));
        // Less than a cent isn't nothing.
        var small = await LookAt(Looks(Weeks(6), WeeksOfUse(6, _ => 500)).Model);
        Assert.Equal(("About 500", "<$0.01", ""), (small.Tokens, small.Cost, small.CostRange));
        Assert.Matches("^Until .+: 40% used$", look.Windows[0].Spoken);
    });

    [Fact]
    public void A_change_names_what_else_it_can_be_and_too_little_says_what_is_missing() => OnWindowThread(async () =>
    {
        double Cut(int week) => week < -5 ? 10_000 : 6_000;
        var (model, _) = Looks(Weeks(11), WeeksOfUse(11, Cut));
        var look = await LookAt(model);
        Assert.Matches(@"^Since about .+, one percent seems to buy about 40% less than before\. By list price it was about \$0\.10 in the 6 windows before, and about \$0\.06 in the 6 since then\. The service or your plan may have changed, but steady use elsewhere would look the same\.$", look.Change);
        Assert.Equal("", look.Early);
        // The plan is known to be the same, and the week before last was given back on its fourth day. Less than a cent is too little to compare.
        var weeks = Weeks(11);
        LimitReading Early(LimitReading r) => r.At > LookNow.AddDays(-12) && r.At < LookNow.AddDays(-9) ? r with { Left = 100, Resets = LookNow.AddDays(-2) } : r;
        (model, _) = Looks(weeks with { With = [weeks.With[0] with { History = [.. weeks.With[0].History.Select(r => Early(r with { Plan = "Pro", Saved = 1 }))] }] }, WeeksOfUse(11, w => Cut(w) / 10));
        look = await LookAt(model);
        Assert.Contains("This compares the 6 windows since then with the 6 before. The service may have changed", look.Change);
        Assert.Matches(@"^1 reset came before its time. It was seen .+ with 60% left, and was due .+[0-9M]\.$", look.Early);
        Assert.StartsWith("An estimate from 6 windows", look.WorthNote);

        (model, _) = Looks(Weeks(2), WeeksOfUse(2, _ => 5_000));
        look = await LookAt(model);
        Assert.Equal(("", "Not known yet. It takes 5 windows in which at least 10% was used here while OmniGraft ran, and there are 3 so far."), (look.Tokens, look.WorthNote));
        // Readings that don't say whose they are.
        var story = Weeks(6);
        (model, _) = Looks(story with { With = [story.With[0] with { Who = null, History = [.. story.With[0].History.Select(r => r with { Who = null })] }] }, WeeksOfUse(6, _ => 5_000));
        look = await LookAt(model);
        Assert.Equal(("", "This can’t be estimated, because it can’t be told whether enough of the readings and tokens are of one person."), (look.Tokens, look.WorthNote));
        Assert.Contains("Somebody else may have been signed in for a part of it.", look.UsedNote);
        Assert.EndsWith("The sign-in doesn’t say whose these readings are, so they may be of more than one person.", look.PastNote);
        (model, _) = Looks(story with { IsKept = false, With = [story.With[0] with { History = [] }] }, WeeksOfUse(1, _ => 5_000));
        look = await LookAt(model);
        Assert.Equal(("No history of limits is kept now. You can turn it on in Settings.", "No history of limits is kept now. You can turn it on in Settings."), (look.PastText, look.WorthNote));
        // The history was turned off, and the old readings are still there.
        (model, _) = Looks(Weeks(2) with { IsKept = false }, WeeksOfUse(2, _ => 5_000));
        look = await LookAt(model);
        Assert.Equal(("No history of limits is kept now. You can turn it on in Settings.", 2), (look.WorthNote, look.Windows.Count));
        // Used at another entry, and nobody knows by whom.
        (model, _) = Looks(story with { With = [.. Weeks(6, new Account { Provider = Provider.ChatGpt, Name = "laptop", DataDir = @"C:\data\laptop" }).With], Account = new() { Provider = Provider.ChatGpt, Name = "laptop", DataDir = @"C:\data\laptop" }, Beside = [story.With[0] with { Who = null, History = [] }] }, WeeksOfUse(6, _ => 5_000), others: [new() { Provider = Provider.ChatGpt, Name = "laptop", DataDir = @"C:\data\laptop" }]);
        look = await LookAt(model);
        Assert.Equal("Some chats of another entry or an added folder may have used this limit too. They aren’t counted here.", look.UsedNote);
        // An entry that shares the limit and wasn't counted.
        (model, _) = Looks(Weeks(6, Looked, new Account { Provider = Provider.ChatGpt, Name = "laptop", DataDir = @"C:\data\laptop" }), WeeksOfUse(6, _ => 5_000));
        Assert.Equal("This can’t be estimated now, because some chats couldn’t be counted.", (await LookAt(model)).WorthNote);
    });

    [Fact]
    public void A_new_reading_leaves_the_card_and_the_keyboard_alone_and_a_choice_outlives_the_reset() => OnWindowThread(async () =>
    {
        IReadOnlyList<WindowStart> running = [new(Looked, "Weekly", LookNow.AddDays(-2), LookNow.AddDays(5)), new(Looked, "5-hour", LookNow.AddHours(-2), LookNow.AddHours(3))];
        LimitCase? story = Weeks(6);
        var backend = new FakeBackend { Tokens = { [Looked.Name] = WeeksOfUse(6, _ => 5_000).Uses.ToList() } };
        var model = new TokensModel(backend, () => [Looked], () => LookNow, default, () => running) { Story = (_, label) => Task.FromResult(label == "Weekly" ? story : null) };
        var window = await Usage(model, 500, 1200);
        await Choose(window, "LimitsTab");
        var box = (LimitLookBox)window.FindName("LookBox");
        var (choice, parts) = ((ComboBox)box.FindName("LimitChoice"), (UIElement)box.FindName("Parts"));
        Assert.Equal((true, 0, false), (box.IsVisible, choice.SelectedIndex, parts.IsVisible));
        choice.SelectedIndex = 1;
        await model.Looking;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(parts.IsVisible);
        // Every column and bar says its value to a screen reader.
        Assert.Equal(model.Look!.Windows.Select(w => w.Spoken), Inside<TokenColumn>(box).Select(c => UIElementAutomationPeer.CreatePeerForElement(c).GetName()));
        Assert.Equal(model.Look.Projects.Select(p => p.Spoken), Inside<ProgressBar>(box).Select(AutomationProperties.GetName));
        var by = (ListBox)box.FindName("ByChoice");
        by.SelectedIndex = 1;
        Assert.True(model.LookByChat);
        by.SelectedItem = null;
        Assert.Equal(1, by.SelectedIndex);

        var (look, shown) = (model.Look, model.LookChoices);
        running = [running[0] with { AsOf = " as of now" }, running[1]];
        await model.LookAgainAsync();
        await model.Looking;
        Assert.Same(look, model.Look);
        Assert.Same(shown, model.LookChoices);
        Assert.Equal(1, choice.SelectedIndex);
        running = [running[1]];
        story = story with { Limit = story.Limit with { Resets = LookNow.AddMinutes(-5) } };
        await model.LookAgainAsync();
        await model.Showing;
        await model.Looking;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        // It has reset and wasn't read again yet. The choice stays, and so do the answers that don't need a reading.
        Assert.Equal((2, true, false), (choice.SelectedIndex, parts.IsVisible, model.Look!.HasParts));
        Assert.Equal(("This limit has reset since it was read. What used it is shown once it was read again.", "About 5 K", 6), (model.Look.UsedNote, model.Look.Tokens, model.Look.Windows.Count));
        // It was read again, but the service names no reset while nothing of it is used. The list above has no line for it then.
        story = story with { Limit = story.Limit with { Resets = null, Remaining = 100 } };
        await model.LookAgainAsync();
        await model.Looking;
        Assert.Equal(("It isn’t known when this limit last reset, so what used it since can’t be told.", 6), (model.Look!.UsedNote, model.Look.Windows.Count));
        // Hidden in Settings, or not of the account any more.
        story = null;
        await model.LookAgainAsync();
        await model.Looking;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(("ChatGPT: Default, Weekly", "", "", "", 0), (((KeyValuePair<string, string>)choice.SelectedItem).Value, model.Look.Tokens, model.Look.WorthNote, model.Look.PastText, model.Look.Windows.Count));
        Assert.StartsWith("This limit isn’t shown now.", model.Look.UsedNote);
        // It was the only one that ran. The card stays with what is known, and goes once nothing is chosen.
        (story, running) = (Weeks(6) with { Limit = Weeks(0).Limit with { Resets = LookNow.AddMinutes(-5) } }, []);
        await model.LookAgainAsync();
        await model.Showing;
        await model.Looking;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal((false, false, true, true, 6), (model.HasReset, model.HasNoReset, box.IsVisible, parts.IsVisible, model.Look!.Windows.Count));
        story = Weeks(6);
        running = [new(Looked, "Weekly", LookNow.AddDays(-2), LookNow.AddDays(5)), new(Looked, "5-hour", LookNow.AddHours(-2), LookNow.AddHours(3))];
        await model.LookAgainAsync();
        await model.Showing;
        await model.Looking;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal((1, "About 5 K", 3), (choice.SelectedIndex, model.Look!.Tokens, model.LookChoices.Count));
        window.Close();
    });

    [Fact]
    public void While_chats_are_counted_no_false_reason_is_given() => OnWindowThread(async () =>
    {
        // Counted some days ago, and used since.
        var (whole, now) = (WeeksOfUse(6, _ => 5_000), LookNow);
        var (backend, held) = (new FakeBackend { Tokens = { [Looked.Name] = whole.Uses.ToList() } }, new ManualResetEventSlim());
        backend.SavedCounts[Looked.Name] = [.. whole.Uses.Where(u => u.At < LookNow.AddDays(-9))];
        backend.Counting = _ => held.Wait(TimeSpan.FromSeconds(30));
        var model = new TokensModel(backend, () => [Looked], () => now, default, () => [new(Looked, "Weekly", LookNow.AddDays(-2), LookNow.AddDays(5))]) { Story = (_, _) => Task.FromResult<LimitCase?>(Weeks(6)) };
        var counting = model.CountAsync();
        for (var i = 0; i < 1000 && !model.HasLooks; i++) await Task.Delay(10);
        Assert.True(model.HasLooks);
        model.LookAt = model.LookChoices[1].Key;
        await model.Looking;
        Assert.Equal(("This can be estimated once your chats are counted.", "Your chats are still being counted."), (model.Look!.WorthNote, model.Look.UsedNote));
        Assert.Equal(6, model.Look.Windows.Count);
        held.Set();
        await counting;
        await model.Showing;
        await model.Looking;
        Assert.Equal(("About 5 K", true), (model.Look!.Tokens, model.Look.HasParts));
        // Counting anew later goes by what was counted until then.
        held.Reset();
        now = LookNow.AddHours(1);
        counting = model.CountAsync();
        model.LookAt = "";
        model.LookAt = model.LookChoices[1].Key;
        await model.Looking;
        Assert.Equal("About 5 K", model.Look!.Tokens);
        held.Set();
        await counting;
    });

    [Fact]
    public void The_past_of_a_limit_is_of_who_is_signed_in_and_asks_nobody() => OnWindowThread(async () =>
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.App, Organisation = "A", Left = 50 }, new Clock());
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        async Task Again() { clock.Now = clock.Now.AddMinutes(2); await model.RefreshAsync(asked: true); await model.Saved; }
        (backend.Organisation, backend.Left) = ("B", 40);
        await Again();
        (backend.Organisation, backend.Left) = ("A", 30);
        await Again();
        var row = model.Rows.Single(r => r.Name == "work");
        var reads = backend.Reads.Count;
        var story = (await model.Tokens().Story!(row.Account, row.Chosen.First(l => l.Limit.Name == "5-hour").Label))!;
        Assert.Equal([50, 30], story.Look(new(new()), clock.Now).Readings.Select(r => r.Left));
        var entry = Assert.Single(story.With);
        Assert.Equal(AppTests.Now.AddMinutes(2), Assert.Single(entry.History, r => r.Name == "5-hour" && entry.Of(r) == Whose.Another).At);
        Assert.Equal((reads, row.Account, true), (backend.Reads.Count, entry.Account, story.IsKept));
        Assert.Null(await model.Tokens().Story!(row.Account, "no such limit"));
    });

    [Fact]
    public void A_limit_that_was_taken_off_after_its_reset_keeps_its_past_until_a_newer_reading() => OnWindowThread(async () =>
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.App, Organisation = "A" }, new Clock());
        backend.Limits["work"] = [new("5-hour", 50, AppTests.Now.AddMinutes(30), TimeSpan.FromHours(5)), new("Weekly", 60, AppTests.Now.AddDays(3), TimeSpan.FromDays(7)), new("Opus weekly", 70, AppTests.Now.AddDays(3), TimeSpan.FromDays(7), Extra: true)];
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        await model.Saved;
        Assert.Equal([("5-hour", false), ("Weekly", false), ("Opus weekly", true)], backend.History["work"].Select(r => (r.Name, r.Extra)));
        var row = model.Rows.Single(r => r.Name == "work");
        // The service can't be asked while it resets.
        (backend.UsageProblem, clock.Now) = (new GraftException("made up"), AppTests.Now.AddHours(1));
        await model.RefreshAsync(asked: true);
        Assert.DoesNotContain(row.RawLimits, l => l.Name == "5-hour");
        var story = await model.Tokens().Story!(row.Account, "5-hour");
        Assert.NotNull(story);
        Assert.Equal((AppTests.Now, 3), (story.Read, story.Limits.Count));
        var facts = story.Look(new(new()), clock.Now);
        Assert.Equal((true, 50.0), (facts.HasReset, Assert.Single(facts.Readings).Left));
        // Hidden by the person, it isn't shown.
        model.Settings.Limits = [new(Provider.Claude, "5-hour") { Hidden = true }];
        Assert.Null(await model.Tokens().Story!(row.Account, "5-hour"));
        model.Settings.Limits = [];
        // A newer reading has no such limit any more.
        (backend.UsageProblem, clock.Now) = (null, AppTests.Now.AddHours(2));
        backend.Limits["work"] = [new("Weekly", 60, AppTests.Now.AddDays(3), TimeSpan.FromDays(7))];
        await model.RefreshAsync(asked: true);
        Assert.Null(row.Over);
        Assert.Null(await model.Tokens().Story!(row.Account, "5-hour"));
    });

    [Fact]
    public void A_limit_that_was_taken_off_goes_when_somebody_else_signs_in() => OnWindowThread(async () =>
    {
        var (backend, clock) = (new FakeBackend { Source = LimitSource.App, Organisation = "A" }, new Clock());
        backend.Limits["work"] = [new("5-hour", 50, AppTests.Now.AddMinutes(30), TimeSpan.FromHours(5)), new("Weekly", 60, AppTests.Now.AddDays(3), TimeSpan.FromDays(7))];
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        var row = model.Rows.Single(r => r.Name == "work");
        (backend.UsageProblem, clock.Now) = (new GraftException("made up"), AppTests.Now.AddHours(1));
        await model.RefreshAsync(asked: true);
        Assert.NotNull(await model.Tokens().Story!(row.Account, "5-hour"));
        // Nothing was read of the new one yet.
        (backend.Organisation, clock.Now) = ("B", AppTests.Now.AddHours(2));
        await model.RefreshAsync(asked: true);
        Assert.Null(await model.Tokens().Story!(row.Account, "5-hour"));
    });

    [Fact]
    public void Shares_of_tokens_have_tokens_beside_them_and_a_past_that_cannot_be_read_says_so() => OnWindowThread(async () =>
    {
        var count = WeeksOfUse(1, _ => 5_000);
        var (model, _) = Looks(Weeks(1), count with { Uses = count.Uses.Select(u => u with { Model = "made-up" }).ToList() });
        var look = await LookAt(model);
        Assert.StartsWith("Shares of the tokens counted", look.UsedNote);
        Assert.Equal("165 K tokens", look.Projects[0].Amount);
        // A count that the app itself calls too low is at least that much.
        (model, _) = Looks(Weeks(1), count with { Uses = count.Uses.Select(u => u with { Model = "made-up", IsLow = true }).ToList() });
        look = await LookAt(model);
        Assert.Equal("165 K+ tokens", look.Projects[0].Amount);
        Assert.Contains("The app marked some counts as too low, so it is at least that much.", look.UsedNote);

        var backend = new FakeBackend { Tokens = { [Looked.Name] = count.Uses.ToList() } };
        model = new(backend, () => [Looked], () => LookNow, default, () => [new(Looked, "Weekly", LookNow.AddDays(-2), LookNow.AddDays(5))]) { Story = (_, _) => Task.FromException<LimitCase?>(new IOException("made up")) };
        look = await LookAt(model);
        Assert.StartsWith("The history couldn’t be read.", look.UsedNote);
        Assert.Equal(("", "", false), (look.WorthNote, look.PastText, look.HasParts));
    });
}
