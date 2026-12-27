using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class StorageModelTests
{
    public StorageModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private const long MB = 1024 * 1024;
    private static readonly LeftSpace Gone = new(@"C:\none\gone_1", Provider.Claude, "gone_1", Use(5, 1), true);

    private static SpaceUse Use(long conversations, long caches, long other = 0) =>
        new(new Dictionary<SpaceKind, long> { [SpaceKind.Conversations] = conversations * MB, [SpaceKind.Caches] = caches * MB, [SpaceKind.Other] = other * MB },
            new Dictionary<CacheKind, long> { [CacheKind.Pages] = caches * MB }, 10, 0, AppTests.Now);

    internal static SpaceReport Report(IReadOnlyList<Account> all, bool isWhole = true) =>
        new(all.Select(a => new AccountSpace(a, a.Name switch { "work" => Use(100, 50), "new" => Use(0, 30, 200), _ => SpaceUse.None }, [])).ToList(), Use(0, 0, 7), [Gone], isWhole, TimeSpan.FromSeconds(12), 40);

    private static async Task<(StorageModel Model, FakeBackend Backend)> Made(Action<FakeBackend>? before = null)
    {
        var backend = new FakeBackend { Measuring = (all, _, _) => Report(all) };
        before?.Invoke(backend);
        var main = new MainModel(backend, () => AppTests.Now);
        await main.LoadAsync();
        await main.Storage.ComeAsync();
        return (main.Storage, backend);
    }

    [Fact]
    public async Task Both_lists_are_sorted_and_add_up_to_the_whole()
    {
        var (model, _) = await Made();
        Assert.Equal(["Claude (new)", "Claude (work)", "OmniGraft itself", "Removed accounts"], model.ByAccount.Select(l => l.Name));
        Assert.Equal(["Other", "Conversations", "Caches"], model.ByKind.Select(l => l.Name));
        Assert.Equal((393 * MB, 393 * MB, "393 MB", "80 MB"), (model.ByAccount.Sum(l => l.Bytes), model.ByKind.Sum(l => l.Bytes), model.Total, model.CanFree));
        Assert.Equal((100, 150 / 2.3), (model.ByAccount[0].Share, model.ByAccount[1].Share));
        Assert.Equal("Conversations 100 MB · Caches 50 MB", model.ByAccount[1].Text.Replace('\u00A0', ' '));
        Assert.Contains("in 12 seconds", model.Status);
        Assert.Equal("Folder “gone__1” of a removed Claude account", Assert.Single(model.Left).Name);
        Assert.StartsWith("Put the folder “gone_1” of a removed Claude account into the Recycle Bin?", model.Left[0].Question);
        Assert.Contains("A sign-in is still in it.", model.Left[0].Text);
    }

    [Fact]
    public async Task Own_files_that_were_not_measured_are_not_said_to_be_missing()
    {
        // Stopped before it came to them, and failed.
        var (stopped, _) = await Made(b => b.Measuring = (all, _, _) => Report(all, isWhole: false) with { Own = SpaceUse.None });
        var (failed, _) = await Made(b => b.Measuring = (_, _, _) => throw new GraftException("No."));
        Assert.All([stopped, failed], m => Assert.Equal(("Not measured yet.", false), (m.OwnNote, m.CanShowOwn)));
        var (none, _) = await Made(b => b.Measuring = (all, _, _) => Report(all) with { Own = SpaceUse.None });
        Assert.Equal("None were found.", none.OwnNote);
        var change = new Changing();
        using var end = change.Hold();
        var measuring = change.Model.ComeAsync();
        Assert.Equal("Waits until the space is measured.", change.Model.OwnNote);
        end.Set();
        await measuring;
    }

    [Fact]
    public async Task After_deleting_the_figures_are_what_is_there_and_not_what_was_measured()
    {
        var own = new Dictionary<OwnKind, long> { [OwnKind.Kept] = 100 * MB, [OwnKind.Logs] = 4 * MB, [OwnKind.Leftovers] = 10 * MB };
        var (model, backend) = await Made(b => b.Measuring = (all, _, _) => Report(all) with { OwnKinds = own, Own = SpaceUse.None with { Kinds = new Dictionary<SpaceKind, long> { [SpaceKind.Copies] = 114 * MB } } });
        // The log grew to 6 MB since, and its older half is in use and stays. The leftovers went by themselves.
        backend.OwnCleaning = () => new(3 * MB, 1, []) { Own = new Dictionary<OwnKind, long> { [OwnKind.Logs] = 3 * MB, [OwnKind.Leftovers] = 0 } };
        await model.CleanOwnAsync(lines => { foreach (var line in lines) line.Chosen = true; return true; });
        Assert.Equal([OwnKind.Leftovers, OwnKind.Logs], backend.OwnDeleted);
        Assert.Equal("103 MB in all. 3.0 MB of it, logs and leftovers, can be deleted.", model.OwnNote);
        Assert.Equal(103 * MB, model.ByAccount.Single(l => l.Name == "OmniGraft itself").Bytes);
        Assert.Equal("3.0 MB deleted. What a program is using stayed.", model.OwnState);
    }

    /// Accounts and a clock that a test can change, and a measuring that goes on until it is told to end.
    private sealed class Changing
    {
        public readonly FakeBackend Backend = new() { Measuring = (all, _, _) => Report(all) };
        public List<Account> Accounts = [Named("work"), Named("new")];
        public DateTimeOffset Now = AppTests.Now;
        public readonly List<string> Told = [];
        public readonly StorageModel Model;
        public Changing() { Model = new(Backend, () => Accounts, () => Now, default); Model.Ended += Told.Add; }
        public static Account Named(string name) => Account.Default(Provider.Claude) with { Name = name, DataDir = @"C:\none\" + name, HomeDir = @"C:\none\home\" + name };

        /// It notices only when it is let, that it was stopped.
        public ManualResetEventSlim Hold()
        {
            var end = new ManualResetEventSlim();
            Backend.Measuring = (all, _, cancel) => { end.Wait(TimeSpan.FromSeconds(20)); return Report(all, isWhole: !cancel.IsCancellationRequested); };
            return end;
        }
    }

    private static async Task Until(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 1000, "It never came."); await Task.Delay(10); } }

    [Fact]
    public async Task Coming_back_while_it_ends_starts_it_anew()
    {
        var it = new Changing();
        using var end = it.Hold();
        var running = it.Model.ComeAsync();
        it.Model.Leave();
        await it.Model.ComeAsync();
        end.Set();
        await running;
        Assert.Equal((false, "393 MB"), (it.Model.IsMeasuring, it.Model.Total));
        Assert.StartsWith("Measured at", it.Model.Status);
        Assert.StartsWith("Measured at", Assert.Single(it.Told));

        // Left for good, it says nothing, and goes on the next time.
        using var second = it.Hold();
        running = it.Model.MeasureOrStopAsync();
        it.Model.Leave();
        second.Set();
        await running;
        Assert.DoesNotContain("Stopped", it.Model.Status);
        Assert.Single(it.Told);
        var count = 0;
        it.Backend.Measuring = (all, _, _) => { count++; return Report(all); };
        await it.Model.ComeAsync();
        await it.Model.ComeAsync();
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Only_the_persons_own_Stop_says_so_and_holds()
    {
        var it = new Changing();
        using var end = it.Hold();
        var running = it.Model.ComeAsync();
        await it.Model.MeasureOrStopAsync();
        end.Set();
        await running;
        Assert.Equal("Stopped after 12 seconds. Only what is listed here was measured.", it.Model.Status);
        it.Model.Leave();
        await it.Model.ComeAsync();
        Assert.StartsWith("Stopped", it.Model.Status);

        it.Backend.Measuring = (all, _, _) => Report(all);
        await it.Model.MeasureOrStopAsync();
        using var second = it.Hold();
        running = it.Model.MeasureOrStopAsync();
        await it.Model.MeasureOrStopAsync();
        second.Set();
        await running;
        Assert.StartsWith("Stopped. These are the figures from ", it.Model.Status);
        Assert.DoesNotContain("yesterday", it.Model.Status);
        it.Now = AppTests.Now.AddDays(1);
        it.Accounts = [it.Accounts[0]];
        Assert.StartsWith("Stopped. These are the figures from yesterday ", it.Model.Status);
        Assert.EndsWith(", and the accounts have changed since.", it.Model.Status);
    }

    [Fact]
    public async Task The_page_follows_the_accounts()
    {
        var it = new Changing();
        await it.Model.ComeAsync();
        it.Model.Leave();
        it.Accounts = [it.Accounts[0]];
        await it.Model.ComeAsync();
        Assert.Equal(["Claude (work)", "OmniGraft itself", "Removed accounts"], it.Model.ByAccount.Select(l => l.Name));

        // Renamed while the page is open, such as by another window: the question is never about old figures.
        it.Accounts = [it.Accounts[0] with { Name = "new" }];
        await it.Model.CleanAsync(_ => throw new InvalidOperationException("It asked."));
        Assert.Contains("measured again", it.Model.CleanState);
        Assert.Contains("Claude (new)", it.Model.ByAccount.Select(l => l.Name));

        // While something else ran.
        await it.Model.CleanAsync(lines => { it.Model.Leave(); it.Accounts = [Changing.Named("work")]; _ = it.Model.ComeAsync(); return false; });
        await Until(() => !it.Model.IsMeasuring);
        Assert.Contains("Claude (work)", it.Model.ByAccount.Select(l => l.Name));
    }

    [Fact]
    public async Task The_time_has_its_day_once_it_isnt_today()
    {
        var it = new Changing();
        await it.Model.ComeAsync();
        Assert.StartsWith("Measured at ", it.Model.Status);
        it.Now = AppTests.Now.AddDays(1);
        Assert.StartsWith("Measured yesterday ", it.Model.Status);
        it.Now = AppTests.Now.AddDays(3);
        Assert.StartsWith("Measured " + AppTests.Now.ToLocalTime().ToString("M"), it.Model.Status);
    }

    [Fact]
    public async Task One_thing_runs_at_a_time_and_a_yes_is_never_lost()
    {
        var it = new Changing();
        var (model, line) = (it.Model, (LeftLine?)null);
        void Off(string why, bool canMeasure)
        {
            Assert.Equal((canMeasure, false, false), (model.CanMeasure, model.CanClean, model.Left[0].IsFree));
            Assert.Equal(why, model.Left[0].Waits);
            Assert.Contains("Delete… w" + why[1..], model.LeftNote);
        }
        await model.ComeAsync();
        line = model.Left[0];
        Assert.Equal((true, true, true), (model.CanMeasure, model.CanClean, line.IsFree));

        using (var end = it.Hold())
        {
            var running = model.MeasureOrStopAsync();
            Off("Waits until the space is measured.", canMeasure: true);
            Assert.Contains("Waits until", model.CleanNote);
            Assert.False(await model.RecycleAsync(line, _ => throw new InvalidOperationException("It asked.")));
            await model.CleanAsync(_ => throw new InvalidOperationException("It asked."));
            end.Set();
            await running;
        }
        it.Backend.Measuring = (_, _, _) => throw new InvalidOperationException("It measured.");
        using (var end = new ManualResetEventSlim())
        {
            var (asked, seen) = (0, "");
            it.Backend.Cleaning = _ => { end.Wait(TimeSpan.FromSeconds(20)); return new(MB, 0, []); };
            var running = model.CleanAsync(_ => { asked++; Off("Waits until the caches are chosen.", canMeasure: false); seen = model.Status; return true; });
            // A double click, and another button before the question is there.
            _ = model.CleanAsync(_ => { asked++; return true; });
            _ = model.MeasureOrStopAsync();
            // The text comes first, and what each line waits for comes last.
            await Until(() => model.CleanState == "Deleting caches…" && model.Left[0].Waits == "Waits until the caches are deleted.");
            Off("Waits until the caches are deleted.", canMeasure: false);
            _ = model.MeasureOrStopAsync();
            end.Set();
            await running;
            Assert.Equal(1, asked);
            Assert.EndsWith("Waits until the caches are chosen.", seen);
            Assert.Equal(["work", "new"], it.Backend.Cleaned);
            Assert.Equal("2.0 MB deleted.", model.CleanState);
        }
        Assert.True(await model.RecycleAsync(model.Left[0], text => { Off("Waits until the folder is in the Recycle Bin.", canMeasure: false); _ = model.MeasureOrStopAsync(); return true; }));
        Assert.Equal((true, false), (model.CanMeasure, model.HasLeft));
    }

    [Theory]
    [InlineData(0, 0, 0, false, "It is empty.")]
    [InlineData(2, 0, 0, false, "Its files have nothing in them.")]
    [InlineData(0, 1, 0, false, "Windows didn’t let OmniGraft look into all of it.")]
    [InlineData(0, 0, 1, false, "It has links to other places. What is there, such as a sign-in, isn’t looked at and stays.")]
    [InlineData(0, 0, 0, true, "It is empty. Some paths in it are too long for the Recycle Bin, so it can’t be deleted here. Open the folder to delete it yourself.")]
    public void A_leftover_folder_is_called_empty_only_when_it_is(int files, int unread, int links, bool isTooLong, string text)
    {
        var line = new LeftLine(Gone with { HasSignIn = false, IsTooLong = isTooLong, Use = SpaceUse.None with { Files = files, Unread = unread, Links = links } });
        Assert.Equal((text, !isTooLong), (line.Text, line.IsFree));
        Assert.Contains(text, line.Question);
    }

    [Fact]
    public async Task A_failure_is_told_and_can_be_tried_again()
    {
        var (model, backend) = await Made(b => b.Measuring = (_, _, _) => throw new GraftException("No."));
        Assert.Equal(("No.", false, false, "–"), (model.Status, model.IsMeasuring, model.CanClean, model.Total));
        backend.Measuring = (all, _, _) => Report(all);
        await model.MeasureOrStopAsync();
        Assert.Equal("393 MB", model.Total);
        backend.Measuring = (_, _, _) => throw new GraftException("No.");
        await model.MeasureOrStopAsync();
        Assert.StartsWith("No. These are the figures from ", model.Status);
    }

    [Fact]
    public async Task Only_the_chosen_caches_go_and_the_figures_follow()
    {
        var (model, backend) = await Made(b => { b.Open.Add("new"); b.Cleaning = a => new(49 * MB, 1, []) { Caches = new Dictionary<CacheKind, long> { [CacheKind.Pages] = 1 * MB } }; });
        IReadOnlyList<CacheLine> lines = [];
        await model.CleanAsync(asked => { lines = asked; return false; });
        Assert.Equal([("Claude (work)", true, true), ("Claude (new)", false, false)], lines.Select(l => (l.Name, l.CanChoose, l.Chosen)));
        Assert.Equal((0, "", true), (backend.Cleaned.Count, model.CleanState, model.CanClean));
        await model.CleanAsync(_ => true);
        Assert.Equal(["work"], backend.Cleaned);
        Assert.Equal("49 MB deleted. What a program is using stayed.", model.CleanState);
        Assert.Equal(("344 MB", "31 MB"), (model.Total, model.CanFree));
    }

    [Fact]
    public async Task What_opened_meanwhile_or_failed_is_said_beside_the_button()
    {
        var (model, _) = await Made(b => b.Cleaning = a => a.Name == "work" ? new(0, 0, ["Claude", "Its own browser"]) { Caches = Use(0, 50).Caches, Problem = "“Cache” was replaced." } : throw new GraftException("It can’t be told what runs."));
        await model.CleanAsync(_ => true);
        Assert.Equal("Nothing was deleted. Still open, so left as it was: Claude (work), the own browser of Claude (work). Claude (work): “Cache” was replaced. Claude (new): It can’t be told what runs.", model.CleanState);
        Assert.Equal("80 MB", model.CanFree);
    }

    [Fact]
    public async Task Nothing_is_asked_while_it_cant_be_told_what_is_open()
    {
        var (model, backend) = await Made();
        backend.OpenProblem = new GraftException("Windows doesn’t say what runs.");
        await model.CleanAsync(_ => throw new InvalidOperationException("It asked."));
        Assert.Equal(("Windows doesn’t say what runs.", true), (model.CleanState, model.CanClean));
    }

    [Fact]
    public async Task A_leftover_folder_goes_or_says_why_it_stays()
    {
        var (model, backend) = await Made(b => b.RecycleProblem = new GraftException("A program is using this folder."));
        var line = model.Left[0];
        Assert.False(await model.RecycleAsync(line, _ => false));
        Assert.Equal("", line.Answer);
        Assert.False(await model.RecycleAsync(line, _ => true));
        Assert.Equal(("A program is using this folder.", true), (line.Answer, line.IsFree));
        model.ShowFolder(line);
        Assert.Equal("The folder is missing.", line.Answer);
        backend.RecycleProblem = null;
        Assert.True(await model.RecycleAsync(line, _ => true));
        Assert.Equal([Gone.Folder], backend.Recycled);
        Assert.False(model.HasLeft);
        Assert.Equal("387 MB", model.Total);
    }

    [Theory]
    [InlineData(0, "0 KB")]
    [InlineData(1, "1 KB")]
    [InlineData(1024 * 1023, "1.0 MB")]
    [InlineData(1024 * 1024 * 3 / 2, "1.5 MB")]
    [InlineData(1024L * 1024 * 188, "188 MB")]
    [InlineData(1024L * 1024 * 1024 * 21, "21 GB")]
    public void Sizes_read_like_those_of_the_Explorer(long bytes, string text) => Assert.Equal(text, StorageModel.Size(bytes));
}
