using System.IO;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Forms = System.Windows.Forms;

namespace OmniGraft.AppTests;

/// What the menu of the icon by the clock has after each choice. "|" is a line between its items.
public sealed class TrayMenuTests
{
    public TrayMenuTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private const string Original = "Show OmniGraft,Mini window,Hide names and emails,|,Claude,Default,work,new,|,Refresh,Start with Windows,Check for updates,Quit";

    private static async Task<(MainModel Model, FakeBackend Backend)> Loaded()
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        return (model, backend);
    }

    private static T Of<T>(MainModel model, Func<Forms.ToolStripItemCollection, T> look, Action? show = null, Action? quit = null)
    {
        // Windows Forms puts its own in place, and what is awaited afterwards would wait for a window thread that isn't there.
        var before = SynchronizationContext.Current;
        try
        {
            using var menu = new Forms.ContextMenuStrip();
            Tray.Fill(menu.Items, model, show ?? (() => { }), quit ?? (() => { }));
            return look(menu.Items);
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    }

    private static string Menu(MainModel model) => Of(model, items => string.Join(",", items.Cast<Forms.ToolStripItem>().Select(i => i is Forms.ToolStripSeparator ? "|" : i.Text!.Trim())));
    private static void Click(MainModel model, string text, Action? show = null, Action? quit = null) =>
        Of(model, items => { items.Cast<Forms.ToolStripItem>().Single(i => i.Text == text).PerformClick(); return 0; }, show, quit);

    [Fact]
    public async Task Without_a_choice_it_is_what_it_always_was()
    {
        var (model, _) = await Loaded();
        Assert.Equal(Original, Menu(model));
        Assert.True(OwnOrder<TrayItem>.IsOriginal(model.Settings.TrayMenuOrder));
    }

    [Fact]
    public async Task Items_are_hidden_moved_and_put_back()
    {
        var (model, _) = await Loaded();
        model.ShowTrayItem(TrayItem.Mini, false);
        model.ShowTrayItem(TrayItem.StartWithWindows, false);
        Assert.Equal("Show OmniGraft,Hide names and emails,|,Claude,Default,work,new,|,Refresh,Check for updates,Quit", Menu(model));
        // Past what is hidden too, one at a time.
        for (var i = 0; i < 4; i++) Assert.True(model.MoveTrayItem(TrayItem.Accounts, up: true));
        Assert.False(model.MoveTrayItem(TrayItem.Accounts, up: true));
        Assert.Equal("Claude,Default,work,new,|,Show OmniGraft,Hide names and emails,Refresh,Check for updates,Quit", Menu(model));
        Assert.False(model.MoveTrayItem(TrayItem.Quit, up: false));
        model.PutBackTrayMenu();
        Assert.Equal("Show OmniGraft,Hide names and emails,|,Claude,Default,work,new,|,Refresh,Check for updates,Quit", Menu(model));
        model.ShowTrayItem(TrayItem.Mini, true);
        model.ShowTrayItem(TrayItem.StartWithWindows, true);
        Assert.Equal(Original, Menu(model));
        Assert.Empty(model.Settings.HiddenTrayItems);
    }

    [Fact]
    public async Task The_window_and_the_end_are_always_in_reach_whatever_the_file_says()
    {
        var (model, _) = await Loaded();
        model.Settings.HiddenTrayItems = [.. Enum.GetNames<TrayItem>()];
        Assert.Equal("Show OmniGraft,|,Quit", Menu(model));
        var (shown, quit) = (0, 0);
        Click(model, "Show OmniGraft", show: () => shown++);
        Click(model, "Quit", quit: () => quit++);
        Assert.Equal((1, 1), (shown, quit));
        model.Settings.HiddenTrayItems = [];
        foreach (var item in new[] { TrayItem.Open, TrayItem.Dictation, TrayItem.Quit }) model.ShowTrayItem(item, false);
        Assert.Empty(model.Settings.HiddenTrayItems);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_line_is_never_first_last_or_beside_another(bool hasAccounts)
    {
        var (model, backend) = await Loaded();
        if (!hasAccounts)
        {
            backend.ListProblem = new GraftException("Broken.");
            model = new MainModel(new FakeBackend { ListProblem = backend.ListProblem });
        }
        var all = Enum.GetValues<TrayItem>();
        var random = new Random(8);
        for (var i = 0; i < 400; i++)
        {
            model.Settings.TrayMenuOrder = [.. all.OrderBy(_ => random.Next()).Select(t => $"{t}")];
            model.Settings.HiddenTrayItems = [.. all.Where(_ => random.Next(2) == 0).Select(t => $"{t}")];
            var menu = Menu(model);
            Assert.False(menu.StartsWith('|') || menu.EndsWith('|') || menu.Contains("|,|"), menu);
            // Neither lost nor there twice.
            Assert.Single(menu.Split(','), "Show OmniGraft");
            Assert.Single(menu.Split(','), "Quit");
        }
    }

    [Fact]
    public async Task What_cannot_wait_comes_whatever_is_hidden()
    {
        var (model, backend) = await Loaded();
        foreach (var item in Enum.GetValues<TrayItem>()) model.ShowTrayItem(item, false);
        Assert.Equal("Show OmniGraft,|,Quit", Menu(model));
        backend.NewVersion = "9.0.0";
        await model.CheckForUpdateAsync();
        Assert.True(model.UpdateIsReady);
        Assert.Equal("Show OmniGraft,|,Restart to update,Quit", Menu(model));
        model.Dictation.Example("Some words");
        Assert.Equal("Show OmniGraft,Copy dictated words,|,Restart to update,Quit", Menu(model));
        model.Dictation.Example("");
        Assert.Equal("Show OmniGraft,Cancel dictation,|,Restart to update,Quit", Menu(model));

        var broken = new MainModel(new FakeBackend { ListProblem = new GraftException("Broken.") });
        await broken.LoadAsync();
        broken.ShowTrayItem(TrayItem.Accounts, false);
        Assert.Contains("|,The account list can’t be read,|", Menu(broken));
    }

    [Fact]
    public async Task The_rings_go_with_the_mini_window_unless_nothing_else_leads_there()
    {
        var (model, _) = await Loaded();
        Assert.False(model.TrayHasRings);
        var went = 0;
        model.GoToRings = () => went++;
        Assert.StartsWith("Show OmniGraft,Mini window,Go to the rings,Hide names", Menu(model));
        Click(model, "Go to the rings");
        Assert.Equal(1, went);
        Assert.Equal("Also in the menu of the icon by the clock", model.MiniNote);
        model.ShowTrayItem(TrayItem.Mini, false);
        Assert.StartsWith("Show OmniGraft,Hide names", Menu(model));
        Assert.Equal("", model.MiniNote);
        Assert.DoesNotContain(KeyTexts(), t => t.Contains("by the clock"));
        model.Keys.TakeAway(KeyAction.Palette);
        Assert.StartsWith("Show OmniGraft,Go to the rings,Hide names", Menu(model));
        Assert.Contains(KeyTexts(), t => t.Contains("by the clock"));
        IEnumerable<string> KeyTexts() => KeyList.Of(model).Single(g => g.Name == "In the rings at the edge").Lines.Select(l => l.Does);
    }

    [Fact]
    public async Task Nothing_says_that_the_menu_hides_names_when_it_does_not()
    {
        var (model, _) = await Loaded();
        Assert.Contains("Ctrl+Shift+H in this window, or the menu of the icon by the clock, hides names and goes back", model.NamesNote);
        model.ShowTrayItem(TrayItem.Names, false);
        Assert.Contains("left out. Ctrl+Shift+H in this window hides names and goes back", model.NamesNote);
        model.Keys.TakeAway(KeyAction.Names);
        Assert.Contains("left out. What a conversation says", model.NamesNote);
        model.ShowTrayItem(TrayItem.Names, true);
        Assert.Contains("left out. The menu of the icon by the clock hides names and goes back to what you had. What", model.NamesNote);
    }

    [Fact]
    public async Task An_item_of_a_later_version_finds_its_place_and_unknown_names_are_kept()
    {
        var (model, _) = await Loaded();
        // Refresh and Dictation are new to this file, and Later is of a version to come.
        model.Settings.TrayMenuOrder = ["Quit", "Later", "Accounts", "Open", "Mini", "Names", "StartWithWindows", "Updates"];
        model.Settings.HiddenTrayItems = ["Later"];
        Assert.Equal([TrayItem.Quit, TrayItem.Accounts, TrayItem.Refresh, TrayItem.Open, TrayItem.Mini, TrayItem.Names, TrayItem.Dictation, TrayItem.StartWithWindows, TrayItem.Updates], TrayMenu.Order(model.Settings));
        Assert.Equal("Quit,|,Claude,Default,work,new,|,Refresh,Show OmniGraft,Mini window,Hide names and emails,Start with Windows,Check for updates", Menu(model));
        model.MoveTrayItem(TrayItem.Accounts, up: false);
        model.ShowTrayItem(TrayItem.Mini, false);
        Assert.Equal("Quit,Later,Refresh,Accounts,Open", string.Join(",", model.Settings.TrayMenuOrder.Take(5)));
        Assert.Equal(["Later", "Mini"], model.Settings.HiddenTrayItems);
        // A number or another spelling isn't a name.
        Assert.Equal(Enum.GetValues<TrayItem>(), TrayMenu.Order(new Settings { TrayMenuOrder = ["8", "quit"] }));
        Assert.True(TrayMenu.Has(new Settings { HiddenTrayItems = ["1", "mini"] }, TrayItem.Mini));
    }

    [Fact]
    public void It_comes_back_and_damaged_settings_give_the_original_menu()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            void Write(string text) => File.WriteAllText(Path.Combine(folder, "settings.json"), text);
            foreach (var bad in new[] { """{ "AlertBelow": 20 }""", """{ "AlertBelow": 20, "TrayMenuOrder": null, "HiddenTrayItems": null }""", """{ "AlertBelow": 20, "TrayMenuOrder": "Quit", "HiddenTrayItems": { "Mini": true } }""", """{ "AlertBelow": 20, "TrayMenuOrder": [3, {}], "HiddenTrayItems": [null, ""] }""" })
            {
                Write(bad);
                var its = Settings.Load(folder);
                Assert.Equal(20, its.AlertBelow);
                Assert.Equal(Enum.GetValues<TrayItem>(), TrayMenu.Order(its));
                Assert.All(Enum.GetValues<TrayItem>(), i => Assert.True(TrayMenu.Has(its, i)));
            }
            Write("""{ "TrayMenuOrder": ["Quit", "Later", "Quit"], "HiddenTrayItems": ["Mini", "Mini", "Later"] }""");
            Settings.Load(folder).Save(folder);
            var saved = Settings.Load(folder);
            Assert.Equal(["Quit", "Later"], saved.TrayMenuOrder);
            Assert.Equal(["Mini", "Later"], saved.HiddenTrayItems);
        }
        finally { Directory.Delete(folder, true); }
    }
}
