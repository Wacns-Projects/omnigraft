using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class TrayIconTests
{
    public TrayIconTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    [DllImport("user32.dll")] private static extern int GetGuiResources(nint process, int kind);

    private static TrayIcon Icon(TrayStyle style, double? shown, string mark = "W", bool low = false) => new(style, mark, shown, low, "", null);

    private static async Task<MainModel> Loaded()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.RefreshAsync();
        return model;
    }

    [Theory]
    [InlineData(0, 14, 0)]
    [InlineData(0.4, 14, 1)]
    [InlineData(50, 14, 7)]
    [InlineData(99, 14, 13)]
    [InlineData(100, 14, 14)]
    public void Only_nothing_looks_empty_and_only_everything_looks_full(double shown, int most, int expected) => Assert.Equal(expected, TrayPicture.Filled(shown, most));

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void Every_amount_looks_different_also_in_one_colour(int size)
    {
        // As in high contrast, where being low has no colour of its own.
        var ink = new TrayInk(Color.White, Color.White, Color.Black);
        foreach (var style in new[] { TrayStyle.Bar, TrayStyle.Ring })
        {
            var inked = new double?[] { null, 0, 5, 25, 50, 75, 95, 100 }.Select(shown =>
            {
                using var picture = TrayPicture.Paint(Icon(style, shown), ink, new(size, size));
                return Enumerable.Range(0, size * size).Sum(i => (int)picture.GetPixel(i % size, i / size).A);
            }).ToList();
            Assert.Equal(inked.Count, inked.Distinct().Count());
            Assert.Equal(inked.Skip(1).Order(), inked.Skip(1));
        }
    }

    [Fact]
    public void No_handle_is_left_behind()
    {
        void Draw() { foreach (var style in Enum.GetValues<TrayStyle>()) using (TrayPicture.Draw(Icon(style, 40), TrayInk.OnDark, new(16, 16))) { } }
        (int, int) Held() { using var me = System.Diagnostics.Process.GetCurrentProcess(); return (GetGuiResources(me.Handle, 0), GetGuiResources(me.Handle, 1)); }
        Draw();
        var before = Held();
        for (var i = 0; i < 300; i++) Draw();
        var after = Held();
        // Other tests may have windows of their own at the same time.
        Assert.InRange(after.Item1 - before.Item1, -10_000, 200);
        Assert.InRange(after.Item2 - before.Item2, -10_000, 200);
    }

    [Fact]
    public void Several_icons_never_share_a_letter()
    {
        AccountRow Row(Provider app, string name, bool isDefault = false) => new(isDefault ? Account.Default(app) : new Account { Provider = app, Name = name, DataDir = "X:" + app + name }, true);
        Assert.Equal(["C", "G", "A"], MainModel.MarksOf([Row(Provider.Claude, "", true), Row(Provider.ChatGpt, "", true), Row(Provider.Antigravity, "", true)]));
        Assert.Equal(["W", "C", "O", "R"], MainModel.MarksOf(Enumerable.Range(0, 4).Select(_ => Row(Provider.Claude, "work"))));
        Assert.Equal(["C", "A"], MainModel.MarksOf([Row(Provider.Claude, "1"), Row(Provider.Claude, "2")]));
    }

    [Fact]
    public async Task Several_accounts_have_an_icon_each_and_at_most_four()
    {
        var model = await Loaded();
        model.TrayShows = Settings.SeveralAccounts;
        // A percentage has no room for a letter.
        Assert.Equal(TrayStyle.Bar, model.TrayStyle);
        Assert.DoesNotContain(model.TrayStyles, s => s.Key == TrayStyle.Number);
        var icons = model.TrayIcons;
        Assert.InRange(icons.Count, 2, MainModel.MostTrayIcons);
        Assert.Equal(icons.Count, icons.Select(i => i.Mark).Distinct().Count());
        model.TrayAccounts = [.. model.TrayCandidates.Select(r => MainModel.Key(r.Account))];
        Assert.Equal(Math.Min(MainModel.MostTrayIcons, model.TrayCandidates.Count), model.TrayIcons.Count);
        var last = model.TrayCandidates[^1];
        model.TrayAccounts = [MainModel.Key(last.Account)];
        Assert.Same(last, Assert.Single(model.TrayIcons).Row);
        Assert.All(model.TrayIcons, i => Assert.InRange(Tray.Hint(i, new string('x', 200)).Length, 10, 127));
        // Back to one, the percentage is the choice again.
        model.TrayShows = Settings.LowestLimit;
        Assert.Equal(TrayStyle.Number, model.TrayStyle);
    }

    [Fact]
    public async Task One_limit_can_be_chosen_and_old_figures_show_no_amount()
    {
        var model = await Loaded();
        var row = model.Rows.First(r => r.IsCurrent && r.Chosen.Count > 1);
        var highest = row.Chosen.MaxBy(l => l.Limit.Remaining);
        (model.TrayShows, model.TrayStyle, model.TrayLimit) = (MainModel.Key(row.Account), TrayStyle.Ring, highest.Limit.Name);
        var icon = Assert.Single(model.TrayIcons);
        Assert.Equal((Math.Floor(highest.Limit.Remaining), TrayStyle.Ring), (icon.Shown!.Value, icon.Style));
        Assert.Contains($", {highest.Label}: ", icon.Words, StringComparison.OrdinalIgnoreCase);
        // The words come first, before the lowest limits.
        Assert.StartsWith("OmniGraft\n" + icon.Words, Tray.Hint(model.Lowest, "", icon.Words));
        model.ShowUsed = true;
        Assert.Equal(100 - Math.Floor(highest.Limit.Remaining), model.TrayIcons[0].Shown);
        model.TrayLimit = "gone";
        Assert.True(model.TrayIcons[0].IsLogo);
        Assert.Contains(model.TrayLimitChoices, c => c == new Choice<string>("gone", "Gone (not there now)"));
        model.TrayLimit = null;
        Assert.Equal("gone", model.TrayLimit);
        model.TrayLimit = "";
        row.UsageFailed = true;
        Assert.True(model.TrayIcons[0].IsLogo);
        (model.TrayShows, model.TrayAccounts) = (Settings.SeveralAccounts, [MainModel.Key(row.Account)]);
        icon = Assert.Single(model.TrayIcons);
        Assert.Equal((false, null), (icon.IsLogo, icon.Shown));
        Assert.EndsWith("no figures of now", Tray.Hint(icon));
    }

    [Fact]
    public void A_bad_choice_costs_only_itself()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "TrayStyle": 9, "TrayLimit": null, "TrayAccounts": [null, "", "a", "a"], "TrayShows": "lowest" }""");
            var read = Settings.Load(folder);
            Assert.Equal((TrayStyle.Number, "", "a", "lowest"), (read.TrayStyle, read.TrayLimit, Assert.Single(read.TrayAccounts), read.TrayShows));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// With one ChatGPT or Claude account that has this much left.
    private static async Task<MainModel> With(double left)
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend);
        await model.LoadAsync();
        backend.Limits["work"] = [new Limit("5-hour", left, DateTimeOffset.Now.AddHours(3), TimeSpan.FromHours(5))];
        var row = model.Rows.Single(r => r.Name == "work");
        await model.RefreshOneAsync(row);
        model.TrayShows = MainModel.Key(row.Account);
        return model;
    }

    [Theory]
    [InlineData((int)TrayStyle.Bar)]
    [InlineData((int)TrayStyle.Ring)]
    public async Task A_last_bit_is_neither_drawn_as_nothing_nor_as_everything(int chosen)
    {
        var style = (TrayStyle)chosen;
        var model = await With(0.6);
        // The number is rounded as in the window.
        Assert.Equal(0, model.TrayIcons[0].Shown);
        model.TrayStyle = style;
        Assert.InRange(model.TrayIcons[0].Shown!.Value, 0.1, 0.9);
        model.ShowUsed = true;
        Assert.InRange(model.TrayIcons[0].Shown!.Value, 99.1, 99.9);
        model.TrayStyle = TrayStyle.Number;
        Assert.Equal(100, model.TrayIcons[0].Shown);
        // With nothing left it is empty.
        model = await With(0);
        model.TrayStyle = style;
        Assert.Equal(0, model.TrayIcons[0].Shown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_used_up_account_is_named_once_under_the_mouse(bool used)
    {
        var model = await With(0);
        model.ShowUsed = used;
        var words = model.TrayIcons[0].Words;
        Assert.EndsWith(used ? "work: all used" : "work: none left", words);
        Assert.Equal("OmniGraft\n" + words, Tray.Hint(model.Lowest.Where(r => r.Name == "work"), "", words));
    }

    /// Two names of system colours are equal also after the colour behind them changed, and the icon would not be drawn again.
    [Fact]
    public void Another_contrast_theme_makes_another_ink()
    {
        var ink = TrayInk.Contrast;
        Assert.All([ink.Text, ink.Low, ink.Back], c => Assert.False(c.IsKnownColor));
        Assert.Equal((SystemColors.WindowText.ToArgb(), SystemColors.Window.ToArgb()), (ink.Text.ToArgb(), ink.Back.ToArgb()));
    }
}
