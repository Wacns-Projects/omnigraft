using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// The palette, the storage and the filter that comes back, while names are hidden.
public sealed partial class HiddenNamesTests
{
    private static async Task PressNames(Window window)
    {
        var held = new byte[256];
        held[0x11] = held[0xA2] = held[0x10] = held[0xA0] = 0x80;
        SetKeyboardState(held);
        try { window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.H) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); }
        finally { SetKeyboardState(new byte[256]); }
        await Settle(window);
    }

    private static List<string> Written(IEnumerable<FoundLine> lines) => Leaks(lines.SelectMany(l => new[] { l.Name, l.Place, l.Why }));

    [Fact]
    public void A_name_that_is_typed_in_the_palette_finds_nothing_while_names_are_hidden() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var settings = window.SettingsHere;
        settings.Choose(settings.Storage);
        await model.Storage.ComeAsync();
        await Settle(window);
        string[] names = [Name, "stripes", "driftwood", "old-client"];
        foreach (var name in names) Assert.True(new PaletteLines(window, model).For(name).Count > 0, name);
        Assert.NotEmpty(settings.Find("driftwood"));
        model.HideNames = true;
        await Settle(window);
        foreach (var name in names)
        {
            Assert.Equal((0, 0), (new PaletteLines(window, model).For(name).Count, settings.Find(name).Count));
            // Together with a word that fits, it says nothing about the name either.
            Assert.Equal(0, new PaletteLines(window, model).For("details " + name).Count);
        }
        var lines = new PaletteLines(window, model).For("details").Lines;
        Assert.Contains(lines, l => l.Place == "ChatGPT account 1");
        Assert.Empty(Written(lines));
        Assert.Contains(new PaletteLines(window, model).For("removed").Lines, l => l.Name == "Folder 1 of a removed Claude account");
        window.Close();
    });

    [Fact]
    public void The_palette_hides_and_shows_names_and_goes_or_is_written_anew() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var palette = Placed(window.MakePalette());
        palette.Owner = window;
        palette.Box.Text = "details";
        await Settle(palette);
        Assert.NotEmpty(Leaks(Words(palette)));
        // As from the menu by the clock.
        model.HideNames = true;
        await Settle(window);
        Assert.Equal((false, null), (palette.IsVisible, palette.Chosen));

        palette = Placed(window.MakePalette());
        palette.Owner = window;
        palette.Box.Text = "details";
        await Settle(palette);
        AssertHidden(palette, "the palette");
        await PressNames(palette);
        Assert.Equal((false, true, "details"), (model.HideNames, palette.IsVisible, palette.Box.Text));
        Assert.NotEmpty(Leaks(Words(palette)));
        await PressNames(palette);
        Assert.Equal((true, false), (model.HideNames, palette.IsVisible));

        var line = new PaletteLines(window, model).For("show names").Lines[0];
        Assert.Equal(("Show names again", KeyList.Names), (line.Name, line.Keys));
        line.Go();
        Assert.False(model.HideNames);
        line = new PaletteLines(window, model).For("hide names").Lines[0];
        Assert.Equal("Hide names and emails", line.Name);
        line.Go();
        Assert.True(model.HideNames);
        window.Close();
    });

    [Fact]
    public void The_key_for_names_is_listed_and_nothing_else_can_take_it() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        Assert.Contains(KeyList.Names, KeyList.Of(model)[0].Lines.Select(l => l.Keys));
        // The box for the shortcut says itself why this one can't be it.
        model.UsageKey.Choosing = () => { };
        await PressNames(window);
        Assert.False(model.HideNames);
        model.UsageKey.Choose(KeyCombination.Parse(KeyList.Names)!);
        Assert.False(model.UsageKey.IsOn);
        Assert.StartsWith("Ctrl+Shift+H already does this in OmniGraft: Hide names and emails, or show them again.", model.UsageKey.State);
        model.UsageKey.Choosing = null;
        // One that was chosen before OmniGraft had its own use for it.
        model.Settings.UsageKey = KeyList.Names;
        model.UsageKey.Start(_ => null);
        Assert.DoesNotContain(KeyList.Names, KeyList.Of(model)[0].Lines.Select(l => l.Keys));
        window.Close();
    });

    [Fact]
    public void What_was_searched_in_the_settings_goes_with_the_names() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        var settings = (SettingsPage)window.Go(Place.Settings);
        await model.Storage.ComeAsync();
        settings.SearchBox.Text = Name;
        await Settle(window);
        model.HideNames = true;
        await Settle(window);
        Assert.Equal("", settings.SearchBox.Text);
        AssertHidden(settings, "the search");
        // What was found with the others is written anew.
        settings.SearchBox.Text = "removed";
        await Settle(window);
        model.HideNames = false;
        await Settle(window);
        Assert.Equal("removed", settings.SearchBox.Text);
        Assert.NotEmpty(Leaks(Words(settings.Results)));
        window.Close();
    });

    private static async Task<(MainModel Main, FakeBackend Backend)> Storage(Action<FakeBackend>? before = null)
    {
        var backend = Planted();
        before?.Invoke(backend);
        var main = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(main);
        await main.LoadAsync();
        await main.Storage.ComeAsync();
        return (main, backend);
    }

    [Fact]
    public void The_name_of_a_removed_account_is_only_taken_out()
    {
        var model = Hiding(Made(Provider.Claude, "zebra"));
        HiddenNames.LearnRemoved(model, [Drift, Client with { Folder = @"X:\old\profiles\claude\zebra", Name = "zebra" }]);
        Assert.Equal(("hidden name", "hidden name"), (HiddenNames.Name(Provider.Claude, "driftwood", null), HiddenNames.Own("driftwood")));
        Assert.Equal(@"X:\old\profiles\claude\hidden name is gone.", HiddenNames.Said(@"X:\old\profiles\claude\driftwood-1a2b3c is gone.", "instead"));
        // One of the same name that is still there goes first.
        Assert.Equal(("Claude 1", "Plan for Claude 1"), (HiddenNames.Name(Provider.Claude, "zebra", null), HiddenNames.Own("Plan for zebra")));
    }

    private static List<string> Written(StorageModel its) => Leaks(its.ByAccount.Select(l => l.Spoken).Concat(its.Left.SelectMany(l => new[] { l.Name, $"{l}", l.Text, l.OpenSpoken, l.DeleteSpoken, l.Answer }))
        .Concat([its.Status, its.CleanState, its.LeftProblem, its.LeftNote]));

    [Fact]
    public async Task Storage_is_written_anew_with_the_same_lines()
    {
        var (main, _) = await Storage();
        var its = main.Storage;
        Assert.NotEmpty(Written(its));
        var left = its.Left;
        main.HideNames = true;
        Assert.Empty(Written(its));
        // The keyboard can be on one of them.
        Assert.Same(left, its.Left);
        Assert.Contains("ChatGPT 1", its.ByAccount.Select(l => l.Name));
        Assert.Equal(["Folder 1 of a removed Claude account", "Folder 2 of a removed Claude account"], left.Select(l => l.Name));
        // It keeps its number when the one before it is gone.
        Assert.True(await its.RecycleAsync(left[0], _ => true));
        Assert.Equal("Folder 2 of a removed Claude account", Assert.Single(its.Left).Name);
        main.HideNames = false;
        Assert.Equal("Folder “old-client” of a removed Claude account", its.Left[0].Name);
        Assert.Contains($"ChatGPT ({Name})", its.ByAccount.Select(l => l.Name));
    }

    [Fact]
    public async Task What_storage_has_to_say_names_nobody()
    {
        var (main, backend) = await Storage(b =>
        {
            b.Measuring = (all, _, _) => Measured(all) with { LeftProblem = @"X:\old\profiles\claude\driftwood is in use." };
            b.Cleaning = _ => new(1 << 20, 0, ["its own browser"]) { Problem = $@"X:\{Name}\Cache is in use." };
            b.RecycleProblem = new GraftException("The folder is called driftwood.1 now.");
        });
        var its = main.Storage;
        // Hidden while it deletes: what is said at the end has been gathered with the names in sight.
        var cleaning = backend.Cleaning;
        using var goes = new SemaphoreSlim(0);
        var count = 0;
        backend.Cleaning = a => { if (Interlocked.Increment(ref count) == 2) goes.Wait(TimeSpan.FromSeconds(20)); return cleaning(a); };
        var work = its.CleanAsync(lines => { foreach (var line in lines) line.Chosen = true; return true; });
        for (var i = 0; Volatile.Read(ref count) < 2; i++) { Assert.True(i < 1000); await Task.Delay(10); }
        main.HideNames = true;
        goes.Release();
        await work;
        Assert.Contains("the own browser of ChatGPT 1", its.CleanState);
        await its.RecycleAsync(its.Left[0], _ => true);
        Assert.NotEqual("", its.Left[0].Answer);
        Assert.StartsWith("Folders of removed accounts can’t be told apart now.", its.LeftProblem);
        Assert.Empty(Written(its));
        // Seen again, all of it says what it said.
        main.HideNames = false;
        Assert.Contains($"the own browser of ChatGPT ({Name})", its.CleanState);
        Assert.Equal("The folder is called driftwood.1 now.", its.Left[0].Answer);
        Assert.Contains("driftwood", its.LeftProblem);
    }

    [Fact]
    public void While_it_is_measured_the_account_has_its_other_name() => OnWindowThread(async () =>
    {
        using var goes = new SemaphoreSlim(0);
        var backend = Planted();
        backend.Measuring = (all, progress, _) =>
        {
            progress.Report(new([], SpaceUse.None, [], false, TimeSpan.FromSeconds(1), 5) { At = all.First(a => a.Name == Name) });
            goes.Wait(TimeSpan.FromSeconds(20));
            return Measured(all);
        };
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var settings = (SettingsPage)window.Go(Place.Settings);
        settings.Choose(settings.Storage);
        await Until(window, () => model.Storage.Status.Contains(Name));
        model.HideNames = true;
        Assert.StartsWith("Measuring ChatGPT 1. 5 files", model.Storage.Status);
        await Settle(window);
        AssertHidden(settings, "Storage");
        goes.Release();
        await Until(window, () => !model.Storage.IsMeasuring);
        window.Close();
    });

    [Fact]
    public void A_folder_that_was_left_is_only_deleted_under_its_real_name() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var settings = (SettingsPage)window.Go(Place.Settings);
        settings.Choose(settings.Storage);
        await Until(window, () => model.Storage is { HasLeft: true, CanMeasure: true, IsMeasuring: false });
        model.HideNames = true;
        await Settle(window);
        var (agrees, first, boxes) = (false, 0, new List<string>());
        HiddenNames.Confirm = (_, _) => { first++; return agrees; };
        QuestionBox.Show = (owner, text, title, _, _) => { Assert.Same(window, owner); boxes.Add($"{title}: {text}"); return MessageBoxResult.Cancel; };
        async Task Delete()
        {
            Inside<Button>(settings.StoragePart.LeftCard).First(b => AutomationProperties.GetName(b) == "Delete the folder 1 of a removed Claude account").RaiseEvent(new(ButtonBase.ClickEvent));
            await Settle(window);
        }
        await Delete();
        Assert.Equal((1, 0, 0), (first, boxes.Count, backend.Recycled.Count));
        agrees = true;
        await Delete();
        Assert.StartsWith("Delete folder: Put the folder “driftwood-1a2b3c” of a removed Claude account into the Recycle Bin?", Assert.Single(boxes));
        Assert.Empty(backend.Recycled);
        // A yes from before the names were hidden is none.
        model.HideNames = false;
        await Settle(window);
        QuestionBox.Show = (_, _, _, _, _) => { model.HideNames = true; return MessageBoxResult.OK; };
        Inside<Button>(settings.StoragePart.LeftCard).First(b => AutomationProperties.GetName(b).StartsWith("Delete the folder “driftwood")).RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.True(model.HideNames);
        Assert.Empty(backend.Recycled);
        window.Close();
    });

    [Fact]
    public void Hiding_answers_the_question_about_caches_and_the_one_to_quit_with_no() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        var quits = 0;
        var window = Placed(new MainWindow(model) { Quit = () => quits++ });
        var settings = (SettingsPage)window.Go(Place.Settings);
        settings.Choose(settings.Storage);
        await Until(window, () => model.Storage.CanClean);
        var closed = false;
        // It comes only when it is known which accounts are open.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            if (window.OwnedWindows.OfType<CachesDialog>().SingleOrDefault(d => d.IsVisible) is not { } dialog) return;
            timer.Stop();
            model.HideNames = true;
            closed = !dialog.IsVisible;
            if (!closed) dialog.Close();
        };
        timer.Start();
        settings.StoragePart.CleanButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => !timer.IsEnabled && model.Storage.CanClean);
        Assert.True(closed);
        Assert.Empty(backend.Cleaned);

        model.HideNames = false;
        void Quit() => new PaletteLines(window, model).For("quit omnigraft").Lines[0].Go();
        QuestionBox.Show = (_, _, _, _, _) => { model.HideNames = true; return MessageBoxResult.OK; };
        Quit();
        Assert.Equal(0, quits);
        QuestionBox.Show = (_, _, _, _, _) => MessageBoxResult.OK;
        Quit();
        Assert.Equal(1, quits);

        model.HideNames = false;
        var keys = Placed(new KeysDialog(model) { Owner = window });
        model.HideNames = true;
        Assert.False(keys.IsVisible);
        window.Close();
    });

    [Fact]
    public async Task A_tag_that_comes_back_waits_until_names_can_be_seen()
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            string Listed() => Settings.Load(folder).Listed;
            async Task<MainModel> Start()
            {
                var backend = Planted();
                backend.SettingsIn = folder;
                var its = new MainModel(backend, () => AppTests.Now);
                HiddenNames.Follow(its);
                await its.LoadAsync();
                return its;
            }
            var model = await Start();
            model.Tag = "stripes";
            model.HideNames = true;
            Assert.Equal(("All", "#stripes"), (model.Shown, Listed()));
            // Closed and opened twice, and the list read again.
            await Start();
            model = await Start();
            await model.LoadAsync();
            Assert.Equal(("All", false, "#stripes"), (model.Shown, model.LeavesOut, Listed()));
            Assert.Empty(Leaks(model.ShownChoices.Select(c => $"{c}")));
            Assert.All(model.Rows, r => Assert.True(r.IsMatch));
            model.HideNames = false;
            Assert.Equal(("#stripes", "#stripes"), (model.Shown, Listed()));
            Assert.Single(model.Rows, r => r.IsMatch);
            // Something else in the search doesn't take its place.
            model.HideNames = true;
            model.Search = "claude";
            model.HideNames = false;
            Assert.Equal(("#stripes", "claude", "#stripes"), (model.Shown, model.Search, Listed()));
            // Another choice does, also when it is taken back.
            model.HideNames = true;
            model.Shown = "Open";
            Assert.Equal("Open", Listed());
            model.Shown = "All";
            Assert.Equal("All", Listed());
            model.HideNames = false;
            Assert.Equal(("All", "All"), (model.Shown, Listed()));
            model.Tag = "stripes";
            model.HideNames = true;
            model.Shown = "Open";
            model.HideNames = false;
            Assert.Equal(("Open", "Open"), (model.Shown, Listed()));
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Names_that_are_shown_before_the_accounts_are_there_leave_the_filter()
    {
        var model = new MainModel(Planted(), () => AppTests.Now);
        HiddenNames.Follow(model);
        (model.Settings.Listed, model.Settings.HideNames) = ("#stripes", true);
        model.HideNames = false;
        await model.LoadAsync();
        Assert.Equal(("#stripes", "#stripes"), (model.Shown, model.Settings.Listed));
    }

    [Fact]
    public async Task The_statement_above_the_list_is_not_there_with_a_filter_that_comes_back()
    {
        async Task<MainModel> Start(string listed, bool hides)
        {
            var its = new MainModel(new DemoBackend());
            HiddenNames.Follow(its);
            (its.Settings.Listed, its.Settings.HideNames) = (listed, hides);
            await its.LoadAsync();
            await Task.WhenAll(its.PollAsync(), its.RefreshAsync());
            return its;
        }
        var model = await Start("All", false);
        Assert.NotNull(model.MostLeft);
        var tag = "#" + model.Rows.SelectMany(r => r.Tags).First();
        foreach (var listed in new[] { "Open", tag })
        {
            model = await Start(listed, false);
            Assert.Equal((listed, null, null), (model.Shown, model.MostLeft, model.RunsOutFirst));
            Assert.DoesNotContain(model.Rows, r => r.LineSaysMost);
        }
        // The tag is put aside, so the whole list is there, and the line with it.
        model = await Start(tag, true);
        Assert.Equal(("All", true), (model.Shown, model.MostLeft is not null));
        model.HideNames = false;
        Assert.Equal((tag, null), (model.Shown, model.MostLeft));
    }
}
