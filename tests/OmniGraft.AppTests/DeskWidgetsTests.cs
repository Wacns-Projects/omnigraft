using System.IO;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// What the widgets on the desktop show, and where they stand.
public sealed class DeskWidgetsTests
{
    public DeskWidgetsTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static ScreenNow Screen(int left, int width, int height, string id) => new(new(left, 0, width, height - 48), 1) { Whole = new(left, 0, width, height), Id = id };
    private static readonly ScreenNow One = Screen(0, 1920, 1080, "a"), Two = Screen(1920, 2560, 1440, "b");

    [Fact]
    public void Each_screen_has_its_own_place_and_one_that_comes_back_gets_its_widgets_back()
    {
        var its = new DeskWidget("1", WidgetKind.Accounts);
        Assert.Null(DeskWidgets.Place(its, [One, Two]));
        its = its.At(new("a", 10, 20)).At(new("b", 30, 40));
        Assert.Equal(("b", 30), (DeskWidgets.Place(its, [One, Two])!.Value.Screen.Id, DeskWidgets.Place(its, [One, Two])!.Value.Spot.Left));
        Assert.Equal(("a", 10), (DeskWidgets.Place(its, [One])!.Value.Screen.Id, DeskWidgets.Place(its, [One])!.Value.Spot.Left));
        // The same monitor at another place on the desk.
        Assert.Equal(-2560, DeskWidgets.Place(its, [One, Screen(-2560, 2560, 1440, "b")])!.Value.Screen.Whole.Left);
        Assert.Null(DeskWidgets.Place(its, [Screen(0, 800, 600, "c")]));
        Assert.Equal([new("b", 30, 40), new("a", 1, 2)], its.At(new("a", 1, 2)).Spots);
    }

    [Theory]
    [InlineData("TopRight", 1596, 24, 1596, 248)] [InlineData("TopLeft", 24, 24, 24, 248)]
    [InlineData("BottomRight", 1596, 808, 1596, 584)] [InlineData("BottomLeft", 24, 808, 24, 584)]
    public void New_ones_stand_beside_each_other_and_not_on_each_other(string corner, int left, int top, int nextLeft, int nextTop)
    {
        var which = Enum.Parse<ScreenCorner>(corner);
        List<ScreenBox> all = [];
        for (var i = 0; i < 12; i++) all.Add(DeskWidgets.Free(One.Area, 300, 200, 24, which, all));
        Assert.Equal((left, top, nextLeft, nextTop), (all[0].Left, all[0].Top, all[1].Left, all[1].Top));
        Assert.All(all, a => Assert.True(a.Inside(One.Area) == a && all.All(b => a == b || a.And(b) is not { Width: > 0, Height: > 0 })));
        Assert.Equal(12, all.Distinct().Count());
        // Larger than the screen, or without any room left, it is still on it.
        Assert.Equal((0, 0), (DeskWidgets.Free(One.Area, 3000, 2000, 24, which, []).Left, DeskWidgets.Free(One.Area, 3000, 2000, 24, which, []).Top));
    }

    [Fact]
    public async Task Each_kind_shows_what_was_read()
    {
        var model = new MainModel(new FakeBackend(), () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync(asked: true);
        Assert.Empty(new Settings().DeskWidgets);
        var row = model.Rows.Single(r => r.Name == "work");
        var key = MainModel.Key(row.Account);
        var name = row.Chosen[0].Limit.Name;
        var all = DeskWidgets.Of(new("1", WidgetKind.Accounts), model);
        Assert.Contains(all.Accounts, a => a.Name == "Claude work" && a.Limits.Count == 1);
        Assert.Equal(row.AllLimits, DeskWidgets.Of(new("2", WidgetKind.Limits, key), model).Accounts.Single().Limits);
        Assert.Equal(row.AllLimits[0], DeskWidgets.Of(new("3", WidgetKind.Figure, key, name), model).Limit);
        Assert.StartsWith("Claude work, ", DeskWidgets.NameOf(new("3", WidgetKind.Figure, key, name), model));
        Assert.Equal("This limit isn’t there now.", DeskWidgets.Of(new("4", WidgetKind.Figure, key, "gone"), model).Note);
        Assert.Equal("This account isn’t in OmniGraft’s list now.", DeskWidgets.Of(new("5", WidgetKind.Limits, "gone"), model).Note);
        // What was chosen for the mini window is for that alone.
        model.MiniLimits = [new(key, name)];
        Assert.Equal(all.Accounts.Count, DeskWidgets.Of(new("1", WidgetKind.Accounts), model).Accounts.Count);
    }

    [Fact]
    public void They_are_kept_for_this_PC_only_and_broken_ones_are_left_out()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var its = new DeskWidget("1", WidgetKind.Figure, "made-up", "5-hour").At(new("a", -3, 4));
            new Settings { DeskWidgets = [its] }.Save(folder);
            var read = Settings.Load(folder);
            Assert.Equal((its.Id, its.Kind, its.Account, its.Limit, its.Spots.Single()), (read.DeskWidgets[0].Id, read.DeskWidgets[0].Kind, read.DeskWidgets[0].Account, read.DeskWidgets[0].Limit, read.DeskWidgets[0].Spots.Single()));
            Assert.DoesNotContain("made-up", $"{SettingsBackup.Of(read, [])}");
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "DeskWidgets": [null, { "Id": "a", "Kind": 99 }, { "Id": "b", "Kind": 2, "Account": "x" }, { "Id": "c", "Kind": 0, "Spots": null }, { "Id": "d", "Kind": 0 }, { "Id": "d", "Kind": 0 }] }""");
            Assert.Equal("d", Settings.Load(folder).DeskWidgets.Single().Id);
        }
        finally { Directory.Delete(folder, true); }
    }
}
