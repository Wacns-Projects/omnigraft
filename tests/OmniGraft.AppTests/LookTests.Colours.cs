using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class LookTests
{
    private static Color Hex(string colour) => (Color)ColorConverter.ConvertFromString(colour);
    /// A page and a card on it.
    private static Color[] Under(bool isDark) => isDark ? [Hex("#202020"), Hex("#2B2B2B")] : [Hex("#F3F3F3"), Hex("#FBFBFB")];
    /// An account that is chosen or under the mouse: SubtleFillColorSecondaryBrush over a card, or over the page where accounts are cards.
    private static Color[] Chosen(bool isDark) => [.. Under(isDark).Select(c => isDark ? Over(c, 0x0F, 255) : Over(c, 0x09, 0))];
    private static Color Over(Color under, int alpha, int ink)
    {
        byte Mix(byte part) => (byte)Math.Round(part + (ink - part) * alpha / 255.0);
        return Color.FromRgb(Mix(under.R), Mix(under.G), Mix(under.B));
    }

    private static double Contrast(Color a, Color b) => TokensWindowTests.ContrastOf(a, b);

    /// How far apart two colours are for somebody who sees like that, in hundredths.
    private static double Apart(Color a, Color b, double[] seen) => (TokensWindowTests.InOklab(seen, a) - TokensWindowTests.InOklab(seen, b)).Length * 100;

    private static void AreApart(IReadOnlyList<Color> all, double most, double few)
    {
        foreach (var (sight, seen) in TokensWindowTests.Sights)
            for (var i = 0; i < all.Count; i++)
                for (var j = 0; j < i; j++)
                    Assert.True(Apart(all[i], all[j], seen) is var apart && apart >= (sight == "all" ? most : few), $"{all[i]} and {all[j]}, {sight}: {apart:0.0}");
    }

    public static TheoryData<string, bool> Accents()
    {
        var all = new TheoryData<string, bool>();
        foreach (var accent in Enum.GetValues<Accent>().Where(a => a != Accent.Windows)) { all.Add($"{accent}", false); all.Add($"{accent}", true); }
        return all;
    }

    [Theory]
    [MemberData(nameof(Accents))]
    public void An_accent_colour_can_be_read_and_is_no_warning(string name, bool isDark)
    {
        var accent = Enum.Parse<Accent>(name);
        var resources = new ResourceDictionary();
        Assert.True(AccentColours.Choose(resources, accent, isHighContrast: false));
        Color Of(ResourceKey key) => (Color)resources[key];
        var (button, links, letters) = isDark ? (Of(SystemColors.AccentColorLight2Key), new[] { Of(SystemColors.AccentColorLight3Key) }, Colors.Black)
            : (Of(SystemColors.AccentColorDark1Key), [Of(SystemColors.AccentColorDark2Key), Of(SystemColors.AccentColorDark3Key)], Colors.White);
        Assert.Equal(AccentColours.Shown(accent, isDark), button);
        Assert.True(Contrast(button, letters) >= 4.5);
        // Under the mouse a tenth of the card shines through.
        foreach (var card in Under(isDark))
            Assert.True(Contrast(Color.FromRgb((byte)(button.R * 0.9 + card.R * 0.1), (byte)(button.G * 0.9 + card.G * 0.1), (byte)(button.B * 0.9 + card.B * 0.1)), letters) >= 4.5);
        // Links, and bars, switches and frames, which need less.
        Assert.All(links.Append(button), c => Assert.All(Under(isDark), under => Assert.True(Contrast(c, under) >= 4.5, $"{c} on {under}")));
        // Selected text is white in both looks.
        var middle = Of(SystemColors.AccentColorKey);
        Assert.True(Contrast(middle, Colors.White) >= 4.5 && Contrast(middle, Under(isDark)[1]) >= 3);
        // The bars of limits have it beside Windows' amber and red.
        foreach (var warning in isDark ? new[] { Hex("#FCE100"), Hex("#FF99A4") } : [Hex("#9D5D00"), Hex("#C42B1C")])
            foreach (var (sight, seen) in TokensWindowTests.Sights) Assert.True(Apart(button, warning, seen) >= (sight == "all" ? 15 : 7.5), $"{accent} and {warning}, {sight}");
        // Nor does it look like one of the apps, or like another accent.
        AppColours.Dress(resources, isDark, isHighContrast: false);
        var usual = TokensWindowTests.Sights[0].Item2;
        Assert.All(Enum.GetValues<Provider>(), app => Assert.True(Apart(button, ((SolidColorBrush)resources[AppColours.KeyOf(app)]).Color, usual) >= 10, $"{accent} and {app}"));
        Assert.All(Enum.GetValues<Accent>().Where(a => a != Accent.Windows && a != accent), other => Assert.True(Apart(button, AccentColours.Shown(other, isDark), usual) >= 8, $"{accent} and {other}"));
    }

    [Fact]
    public void Windows_own_accent_comes_back_and_high_contrast_never_has_another_one()
    {
        var resources = new ResourceDictionary();
        Assert.False(AccentColours.Choose(resources, Accent.Windows, isHighContrast: false));
        Assert.True(AccentColours.Choose(resources, Accent.Violet, isHighContrast: false));
        // The same again needs no new theme.
        Assert.False(AccentColours.Choose(resources, Accent.Violet, isHighContrast: false));
        Assert.True(AccentColours.Choose(resources, Accent.Violet, isHighContrast: true));
        Assert.Empty(resources);
        AccentColours.Choose(resources, Accent.Blue, isHighContrast: false);
        Assert.True(AccentColours.Choose(resources, Accent.Windows, isHighContrast: false));
        Assert.Empty(resources);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_clearer_colours_are_told_apart_by_people_who_see_little_red_green_or_blue(bool isDark)
    {
        var resources = new ResourceDictionary();
        AppColours.Dress(resources, isDark, isHighContrast: false, isClear: true);
        Color Of(string key) => ((SolidColorBrush)resources[key]).Color;
        Color[] limits = [Of(AppColours.Fine), Of(AppColours.Amber), Of(AppColours.Red)], apps = [.. Enum.GetValues<Provider>().Select(p => Of(AppColours.KeyOf(p)))];
        // Farther than what is enough, or this choice would be of no use.
        AreApart(limits, 25, 18);
        AreApart(apps, 20, 13.5);
        Assert.All(limits.Concat(apps), c => Assert.All(Under(isDark).Concat(Chosen(isDark)), under => Assert.True(Contrast(c, under) >= 3, $"{c} on {under}")));
        Assert.All(apps, c => Assert.True(Contrast(c, Of("OnAppBrush")) >= 4.5));
        // Better than the usual ones, for each kind.
        var usual = new ResourceDictionary();
        AppColours.Dress(usual, isDark, isHighContrast: false);
        double Worst(IReadOnlyList<Color> all) => TokensWindowTests.Sights.Skip(1).Min(s => all.SelectMany((a, i) => all.Take(i).Select(b => Apart(a, b, s.Item2))).Min());
        Assert.True(Worst(apps) > Worst([.. Enum.GetValues<Provider>().Select(p => ((SolidColorBrush)usual[AppColours.KeyOf(p)]).Color)]) * 1.5);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void The_theme_marks_a_chosen_account_as_the_checks_of_contrast_take_it(string theme)
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        _ = Application.ResourceAssembly;
        var colours = new ResourceDictionary { Source = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml", UriKind.Relative) };
        var its = ((SolidColorBrush)colours["SubtleFillColorSecondaryBrush"]).Color;
        Assert.Equal(theme == "Dark" ? Hex("#0FFFFFFF") : Hex("#09000000"), its);
    }

    [Theory]
    [InlineData("Light", false)]
    [InlineData("Dark", false)]
    [InlineData("HC", true)]
    public void Without_that_choice_and_in_high_contrast_bars_have_the_colours_of_the_theme(string theme, bool isHighContrast)
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        _ = Application.ResourceAssembly;
        var colours = new ResourceDictionary { Source = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml", UriKind.Relative) };
        AppColours.Dress(colours, theme == "Dark", isHighContrast, isClear: isHighContrast);
        Color Of(string key) => ((SolidColorBrush)colours[key]).Color;
        Assert.Equal((isHighContrast ? SystemColors.HighlightColor : Of("AccentFillColorDefaultBrush"), Of("SystemFillColorCautionBrush"), Of("SystemFillColorCriticalBrush")), (Of(AppColours.Fine), Of(AppColours.Amber), Of(AppColours.Red)));
        // In high contrast a button has the colour of the window, and so the empty part of a bar would have.
        Assert.Equal(isHighContrast ? SystemColors.WindowTextColor : Of("ControlStrongFillColorDefaultBrush"), Of(AppColours.Track));
        if (isHighContrast) Assert.All(Enum.GetValues<Provider>(), p => Assert.Equal(SystemColors.WindowTextColor, Of(AppColours.KeyOf(p))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_example_beside_the_choice_has_the_colours_there_are_now(bool rings) => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window, page) = await Settings();
        AppColours.Dress(window.Resources, isDark: false, isHighContrast: false, isClear: true);
        await Idle(window);
        Color Of(string key) => ((SolidColorBrush)window.FindResource(key)).Color;
        var bars = TokensWindowTests.Inside<ProgressBar>(page.Colours.Limits).Select(b => ((SolidColorBrush)b.Foreground).Color);
        Assert.Equal([Of(AppColours.Fine), Of(AppColours.Amber), Of(AppColours.Red)], bars);
        // What is low is also written, for whoever sees no colour at all.
        Assert.Contains(TokensWindowTests.Inside<TextBlock>(page.Colours.Limits), t => t.Text == "Low: 6% left");
        if (rings)
        {
            var ring = new ContentControl { ContentTemplate = (DataTemplate)page.Colours.FindResource("RingLimit"), Content = page.Colours.Limits.Items[1] };
            window.Content = ring;
            await Idle(window);
            Assert.Equal(Of(AppColours.Amber), ((SolidColorBrush)Assert.Single(TokensWindowTests.Inside<Ring>(ring)).Fill!).Color);
        }
        else
        {
            page.Colours.AccentChoice.SelectedValue = Accent.Violet;
            page.Colours.ClearSwitch.IsChecked = true;
            await Idle(window);
            Assert.Equal((Accent.Violet, true), (model.Settings.Accent, model.Settings.ClearColours));
            Assert.Equal(["Same as Windows", "Blue", "Teal", "Violet", "Grey"], page.Colours.AccentChoice.Items.Cast<AccentLine>().Select(a => a.ToString()));
            var line = page.Colours.AccentChoice.Items.Cast<AccentLine>().Single(a => a.Key == Accent.Violet);
            Assert.Equal(AccentColours.Shown(Accent.Violet, isDark: false), ((SolidColorBrush)line.Fill).Color);
        }
        window.Close();
    });

    [Fact]
    public void The_example_of_limits_follows_what_was_chosen_for_limits() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window, page) = await Settings();
        List<LimitRow> Rows() => [.. page.Colours.Limits.Items.Cast<LimitRow>()];
        Assert.Equal(["72% left", "20% left", "Low: 6% left"], Rows().Select(r => r.LeftText));
        model.ShowUsed = true;
        await Idle(window);
        Assert.Equal(["28% used", "80% used", "Low: 94% used"], Rows().Select(r => r.LeftText));
        foreach (var red in App.Settings.RedChoices)
            foreach (var amber in App.Settings.AmberChoices)
            {
                (model.RedBelow, model.AmberBelow) = (red, amber);
                await Idle(window);
                Assert.Equal([(false, false), (false, amber > red), (true, false)], Rows().Select(r => (r.IsLow, r.IsAmber)));
                Assert.All(Rows(), r => Assert.Equal((r.Remaining < red, r.Remaining >= red && r.Remaining < amber), (r.IsLow, r.IsAmber)));
            }
        Assert.Empty(TokensWindowTests.Inside<Ring>(page.Colours.Limits));
        model.Rings = true;
        await Idle(window);
        Assert.Equal(3, TokensWindowTests.Inside<Ring>(page.Colours.Limits).Count());
        Assert.Empty(TokensWindowTests.Inside<ProgressBar>(page.Colours.Limits));
        Assert.All(Rows(), r => Assert.Equal("Resets 14:30", r.Resets));
        model.ShowCountdown = true;
        await Idle(window);
        Assert.All(Rows(), r => Assert.Equal("Resets in 5 h 30 min", r.Resets));
        window.Close();
    }, "de-DE");

    [Fact]
    public void Another_accent_or_set_of_colours_dresses_the_app_at_once()
    {
        var model = new MainModel(new DemoBackend());
        // The app dresses itself anew on this, and by then the choice has to be there.
        var seen = new List<(Accent, bool)>();
        model.ThemeChanged += () => seen.Add((model.Accent, model.ClearColours));
        model.Accent = Accent.Teal;
        model.ClearColours = true;
        Assert.Equal([(Accent.Teal, false), (Accent.Teal, true)], seen);
    }

    [Fact]
    public void A_wrong_colour_in_the_settings_costs_only_itself()
    {
        var root = System.IO.Directory.CreateTempSubdirectory().FullName;
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "settings.json"), """{"Accent":99,"ClearColours":true,"Rings":true}""");
            var its = App.Settings.Load(root);
            Assert.Equal((Accent.Windows, true, true), (its.Accent, its.ClearColours, its.Rings));
            new App.Settings { Accent = Accent.Teal, ClearColours = true }.Save(root);
            Assert.Equal((Accent.Teal, true), (App.Settings.Load(root).Accent, App.Settings.Load(root).ClearColours));
        }
        finally { System.IO.Directory.Delete(root, true); }
    }

    [Fact]
    public void People_find_these_choices_by_the_words_they_use() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (_, window, page) = await Settings();
        foreach (var (typed, name) in new[]
        {
            ("colorblind", "Colours that are easier to tell apart"), ("colourblind", "Colours that are easier to tell apart"), ("color blind", "Colours that are easier to tell apart"),
            ("red green", "Colours that are easier to tell apart"), ("deuteranopia", "Colours that are easier to tell apart"),
            ("zoom in", "Zoom"), ("zoom out", "Zoom"), ("larger text", "Zoom"), ("magnifier", "Zoom"),
            ("gray", "Accent colour"), ("grey", "Accent colour"), ("theme color", "Accent colour"), ("accent color", "Accent colour"),
            ("24 hour", "Show times in"), ("military time", "Show times in"),
        })
            Assert.True(page.Find(typed).Any(f => f.Setting.Name == name), typed);
        window.Close();
    });
}
