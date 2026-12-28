using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class LookTests
{
    /// Every colour in steps of 51, and some between them.
    private static IEnumerable<Color> ManyColours()
    {
        for (var r = 0; r < 256; r += 51) for (var g = 0; g < 256; g += 51) for (var b = 0; b < 256; b += 51) yield return Color.FromRgb((byte)r, (byte)g, (byte)b);
        foreach (var its in new[] { "#010101", "#F2F2F2", "#1F1F2F", "#FEFE00", "#0000FE", "#7F7F80", "#1E6FC4" }) yield return Hex(its);
    }
    private static readonly string[] LightText = ["#9D5D00", "#C42B1C", "#0F7B0F"], DarkText = ["#FCE100", "#FF99A4", "#6CCB5F"];
    /// The text of the theme, its quiet text, and its colours for warnings.
    private static IEnumerable<Color> TextOn(Color under, bool isDark) =>
        [Over(under, isDark ? 0xFF : 0xE4, isDark ? 255 : 0), Over(under, isDark ? 0xC5 : 0x9E, isDark ? 255 : 0), .. (isDark ? DarkText : LightText).Select(Hex)];
    private static Color[] On(Color page, bool isDark) => [page, Shade.Card(page, isDark)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_text_can_be_read_on_a_page_of_any_colour(bool isDark)
    {
        foreach (var wanted in ManyColours())
            foreach (var under in On(Shade.Page(wanted, isDark), isDark))
                foreach (var text in TextOn(under, isDark))
                    Assert.True(Contrast(text, under) >= 4.5, $"{text} on {under}, for {wanted}: {Contrast(text, under):0.00}");
        // What can be read as it is stays as it is.
        Assert.Equal(Hex(isDark ? "#101820" : "#F6FAF4"), Shade.Page(Hex(isDark ? "#101820" : "#F6FAF4"), isDark));
        Assert.Equal(Shade.UsualPage(isDark), Shade.Page(Shade.UsualPage(!isDark), isDark));
    }

    /// A tint that nobody could see would be no colour of one's own.
    [Theory]
    [InlineData("#1E6FC4")]
    [InlineData("#C00000")]
    [InlineData("#2E8B57")]
    public void A_page_keeps_the_kind_of_colour_that_was_chosen(string wanted)
    {
        foreach (var isDark in new[] { false, true })
        {
            var (page, own) = (Shade.Page(Hex(wanted), isDark), Hex(wanted));
            Assert.NotEqual(Shade.UsualPage(isDark), page);
            byte[] parts = [own.R, own.G, own.B], got = [page.R, page.G, page.B];
            Assert.Equal(got.Max(), got[Array.IndexOf(parts, parts.Max())]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Buttons_and_links_of_any_colour_can_be_read_on_a_page_of_any_colour(bool isDark)
    {
        var letters = isDark ? Colors.Black : Colors.White;
        foreach (var ready in Enum.GetValues<Accent>().Select(AccentColours.Of).OfType<AccentColours.Shades>())
            foreach (var under in On(Shade.Worst(Shade.UsualPage(isDark), isDark), isDark))
                Assert.True(Contrast(isDark ? AccentColours.DarkLink(ready.Dark) : AccentColours.LightLink(ready.Light), under) >= 4.5, $"{ready} on {under}");
        foreach (var page in new[] { "#F3F3F3", "#0000FF", "#FFFF00", "#00FF00", "#FF0000", "#000000", "#FFFFFF" })
            foreach (var wanted in ManyColours())
            {
                var (light, dark) = (Shade.Page(Hex(page), false), Shade.Page(Hex(page), true));
                var its = Shade.Accent(wanted, light, dark);
                var resources = new ResourceDictionary();
                AccentColours.Choose(resources, its, isHighContrast: false);
                Color Of(ResourceKey key) => (Color)resources[key];
                var button = isDark ? its.Dark : its.Light;
                var links = isDark ? new[] { Of(SystemColors.AccentColorLight3Key) } : [Of(SystemColors.AccentColorDark2Key), Of(SystemColors.AccentColorDark3Key)];
                var why = $"{wanted} on {page}: {its}";
                Assert.True(Contrast(button, letters) >= 4.5, why);
                foreach (var under in On(Shade.Worst(Shade.UsualPage(isDark), isDark), isDark)) Assert.True(Contrast(button, under) >= 3, $"A bar on {under}, {why}");
                // Also over the worst that can shine through, or be in a picture.
                foreach (var under in new[] { Shade.Worst(isDark ? dark : light, isDark), Shade.Worst(Shade.UsualPage(isDark), isDark) }.SelectMany(p => On(p, isDark)))
                    Assert.All(links, c => Assert.True(Contrast(c, under) >= 4.5, $"{c} on {under}, {why}"));
                foreach (var under in On(isDark ? dark : light, isDark))
                {
                    Assert.All(links.Append(button), c => Assert.True(Contrast(c, under) >= 4.5, why));
                    Assert.True(Contrast(Shade.Over(under, Color.FromArgb(230, button.R, button.G, button.B)), letters) >= 4.4, why);
                }
                Assert.True(Contrast(its.Middle, Colors.White) >= 4.5 && Contrast(its.Middle, Shade.Card(isDark ? dark : light, isDark)) >= 3, why);
            }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Marks_of_apps_and_accounts_are_seen_on_every_ready_made_scheme(bool isDark)
    {
        var marks = new ResourceDictionary();
        AppColours.Dress(marks, isDark, isHighContrast: false);
        var all = Enum.GetValues<Provider>().Select(AppColours.KeyOf).Concat(AccountMarks.Colours.Select(AppColours.KeyOf)).Select(k => ((SolidColorBrush)marks[k]).Color).ToList();
        foreach (var scheme in Enum.GetValues<Scheme>().Where(s => s is not (Scheme.Own or Scheme.Original)))
        {
            var look = Schemes.Of(scheme, Accent.Windows);
            var page = look.Page(isDark)!.Value;
            // No worse than on the page of Windows, where they were checked.
            foreach (var mark in all)
                Assert.True(Contrast(mark, page) >= Contrast(mark, Shade.UsualPage(isDark)) - 0.01, $"{mark} on {scheme}");
            Assert.False(Shade.IsLikeWarning(isDark ? look.Accent!.Dark : look.Accent!.Light, isDark));
            Assert.NotEqual(Shade.UsualPage(isDark), page);
        }
    }

    [Fact]
    public void An_accent_like_a_warning_leaves_the_bars_of_limits_blue()
    {
        Assert.True(Shade.IsLikeWarning(Hex("#C42B1C"), false) && Shade.IsLikeWarning(Hex("#FCE100"), true) && Shade.IsLikeWarning(Hex("#2E5A1C"), false));
        Assert.False(Shade.IsLikeWarning(Hex("#07519D"), false) || Shade.IsLikeWarning(Hex("#6AB4FF"), true));
        var model = new MainModel(new DemoBackend()) { Scheme = Scheme.Own, OwnAccent = "#C42B1C" };
        Assert.Contains("bars of limits are blue in the light", model.OwnAccentNote);
        // A violet that only people who see little blue could mix up.
        model.OwnAccent = "#9A44B8";
        Assert.Contains("People who see little red, green or blue could take it for the amber or red of a low limit, so bars of limits are blue in the light", model.OwnAccentNote);
        Assert.DoesNotContain("close to the amber", model.OwnAccentNote);
        model.OwnAccent = "#1E6FC4";
        Assert.DoesNotContain("bars", model.OwnAccentNote);
        Assert.Contains("It is close to the colour of Antigravity", model.OwnAccentNote);
        model.OwnAccent = "#A000A0";
        Assert.DoesNotContain("colour of", model.OwnAccentNote);
        model.OwnAccent = "#B84F22";
        Assert.Contains("It is close to the colour of Claude", model.OwnAccentNote);
        // Many people have neither Kimi nor Grok, and then no chart has their colours.
        foreach (var its in new[] { "#750063", "#1F1F23", "#F3A2FC", "#FAFAFC" })
        {
            model.OwnAccent = its;
            Assert.DoesNotContain("colour of", model.OwnAccentNote);
        }
        var resources = new ResourceDictionary();
        AppColours.DressFine(resources, isDark: false);
        Assert.False(Shade.IsLikeWarning(((SolidColorBrush)resources[AppColours.Fine]).Color, false));
    }

    [Fact]
    public void High_contrast_leaves_nothing_of_a_scheme_and_the_original_neither()
    {
        var resources = new ResourceDictionary();
        Schemes.Choose(resources, Hex("#EEF4FF"), isDark: false, isHighContrast: false);
        Assert.Equal(Hex("#EEF4FF"), ((SolidColorBrush)resources["SolidBackgroundFillColorBaseBrush"]).Color);
        Schemes.Choose(resources, Hex("#EEF4FF"), isDark: false, isHighContrast: true);
        Assert.Empty(resources);
        Schemes.Choose(resources, Hex("#101820"), isDark: true, isHighContrast: false);
        Schemes.Choose(resources, null, isDark: true, isHighContrast: false);
        Assert.Empty(resources);
        Assert.Null(WindowPaint.Of(WindowBack.Solid, Hex("#EEF4FF"), false, isHighContrast: true, seesThrough: true, Brushes.Red));
    }

    /// A key that the theme no longer has would colour nothing.
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void The_theme_has_every_part_that_a_scheme_colours(string theme) => TokensWindowTests.OnWindowThread(() =>
    {
        var its = new ResourceDictionary { Source = new($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml") };
        foreach (var key in Schemes.Places.Concat(Shade.StrongWarnings(false).Select(w => w.Key))) Assert.True(its.Contains(key), key);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Text_can_be_read_over_whatever_shines_through_and_on_every_picture(bool isDark)
    {
        void Check(Color page, string why)
        {
            // A line that is chosen or under the mouse too.
            foreach (var under in On(page, isDark).SelectMany(u => new[] { u, isDark ? Over(u, 0x0F, 255) : Over(u, 0x09, 0) }))
                foreach (var text in new[] { Over(under, isDark ? 0xFF : 0xE4, isDark ? 255 : 0), Over(under, isDark ? 0xC5 : 0x9E, isDark ? 255 : 0) }.Concat(Shade.StrongWarnings(isDark).Select(w => w.Its)))
                    Assert.True(Contrast(text, under) >= 4.5, $"{text} on {under}, {why}: {Contrast(text, under):0.00}");
        }
        foreach (var wanted in ManyColours())
            foreach (var behind in new[] { Colors.Black, Colors.White }) Check(Shade.Over(behind, Shade.Veiled(Shade.Page(wanted, isDark))), $"{wanted} over {behind}");
        var points = ManyColours().SelectMany(c => new byte[] { c.B, c.G, c.R, 0 }).ToArray();
        var soft = (byte[])points.Clone();
        Shade.Soften(soft, isDark);
        for (var i = 0; i < points.Length; i += 4) Check(Color.FromRgb(soft[i + 2], soft[i + 1], soft[i]), $"{points[i + 2]}, {points[i + 1]}, {points[i]} in a picture");
        // It can still be made out.
        byte[] ends = [0, 0, 0, 0, 255, 255, 255, 0];
        Shade.Soften(ends, isDark);
        Assert.True(ends[4] - ends[0] >= 30);
    }

    [Theory]
    [InlineData("#1e6fC4", "#1E6FC4")]
    [InlineData("1E6FC4", "")]
    [InlineData("#1E6FC", "")]
    [InlineData("#1E6FC4FF", "")]
    [InlineData("#+E6FC4", "")]
    [InlineData("# E6FC4", "")]
    [InlineData("#١١١١١١", "")]
    [InlineData("Red", "")]
    [InlineData("ContextColor file://a/b.icc 1,1,1", "")]
    [InlineData(null, "")]
    public void Only_a_plain_code_is_a_colour(string? text, string wanted) => Assert.Equal(wanted, Shade.Clean(text));

    [Fact]
    public void A_wrong_scheme_or_background_in_the_settings_costs_only_itself()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "settings.json"), """{"Scheme":77,"OwnPage":"file://a/b","OwnAccent":"#1e6fc4","WindowBack":-1,"Rings":true}""");
            var its = App.Settings.Load(root);
            Assert.Equal((Scheme.Original, "", "#1E6FC4", WindowBack.Windows, true), (its.Scheme, its.OwnPage, its.OwnAccent, its.WindowBack, its.Rings));
            File.WriteAllText(Path.Combine(root, "settings.json"), """{"OwnPage":null,"OwnAccent":null,"Rings":true}""");
            its = App.Settings.Load(root);
            Assert.Equal(("", "", true), (its.OwnPage, its.OwnAccent, its.Rings));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Own_colours_begin_with_those_there_are_and_a_wrong_one_is_said_beside_the_box()
    {
        var model = new MainModel(new DemoBackend());
        var dressed = 0;
        model.ThemeChanged += () => dressed++;
        model.Scheme = Scheme.Forest;
        Assert.False(model.CanChooseAccent);
        Assert.Contains("Forest", model.AccentNote);
        model.Scheme = Scheme.Own;
        Assert.Equal(("#2E8B57", "#237E97"), (model.OwnPage, model.OwnAccent));
        Assert.Equal(Schemes.Of(Scheme.Forest, Accent.Windows).LightPage, Schemes.Of(model.Settings).LightPage);
        Assert.Equal(2, dressed);
        model.OwnPage = "blue";
        Assert.Equal(("#2E8B57", 2), (model.OwnPage, dressed));
        Assert.StartsWith("“blue” is no colour", model.OwnPageNote);
        model.OwnPage = " 402060 ";
        Assert.Equal(("#402060", 3), (model.OwnPage, dressed));
        Assert.StartsWith("Used as #", model.OwnPageNote);
        model.OwnPage = "#FFFFFF";
        Assert.StartsWith("Used as it is in the light look", model.OwnPageNote);
        // They are there again later.
        model.Scheme = Scheme.Original;
        Assert.True(model.CanChooseAccent);
        model.Scheme = Scheme.Own;
        Assert.Equal("#FFFFFF", model.OwnPage);
    }

    [Fact]
    public async Task A_theme_file_holds_two_colours_and_nothing_else_of_it_counts()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var file = Path.Combine(root, "a" + ThemeFile.Ending);
            var model = new MainModel(new DemoBackend()) { Scheme = Scheme.Own, OwnPage = "#402060", OwnAccent = "#00AA88" };
            await model.SaveThemeAsync(file);
            Assert.Contains("Saved as a.omnigraft-theme", model.ThemeState);
            Assert.DoesNotContain(root, File.ReadAllText(file));
            var other = new MainModel(new DemoBackend());
            Assert.False(other.CanSaveTheme);
            await other.OpenThemeAsync(file);
            Assert.Equal((Scheme.Own, "#402060", "#00AA88"), (other.Scheme, other.OwnPage, other.OwnAccent));
            Assert.Contains("a.omnigraft-theme", other.ThemeState);
            // The colours of before can come back, once.
            Assert.True(other.CanPutThemeBack);
            other.PutThemeBack();
            Assert.Equal((Scheme.Original, false), (other.Scheme, other.CanPutThemeBack));
            await other.OpenThemeAsync(file);
            other.OwnAccent = "#00AA89";
            Assert.False(other.CanPutThemeBack);
            other.OwnAccent = "#00AA88";
            const string good = "\"format\":\"omnigraft-theme\",\"version\":1,\"background\":\"#102030\",\"accent\":\"#AABBCC\"";
            File.WriteAllText(file, "{" + good + ",\"wallpaper\":\"C:\\\\a.png\",\"style\":\"<Style/>\"}");
            Assert.Equal(("#102030", "#AABBCC"), ThemeFile.Read(file));
            foreach (var bad in new[]
            {
                "", "[]", "null", "{}", "{" + good, "{" + good.Replace("omnigraft-theme", "other") + "}", "{" + good.Replace("#102030", "#10203") + "}", "{" + good.Replace("\"#AABBCC\"", "7") + "}",
                "{" + good.Replace("#AABBCC", "sc#1,1,1") + "}", "{" + good + ",\"accent\":\"#000000\"}", "{" + good.Replace(":1,", ":2,") + "}", "{" + good.Replace(":1,", ":\"1\",") + "}", "{" + good + ",\"x\":\"" + new string('a', 70_000) + "\"}",
                "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"/>",
            })
            {
                File.WriteAllText(file, bad);
                Assert.Throws<GraftException>(() => ThemeFile.Read(file));
                await other.OpenThemeAsync(file);
                Assert.StartsWith("The theme wasn’t taken.", other.ThemeState);
                Assert.Equal(("#402060", "#00AA88"), (other.OwnPage, other.OwnAccent));
            }
            File.Delete(file);
            Assert.Contains("can’t be opened", Assert.Throws<GraftException>(() => ThemeFile.Read(file)).Message);
        }
        finally { Directory.Delete(root, true); }
    }

    private static byte[] Drawn(int wide, int high, BitmapEncoder encoder, Color colour)
    {
        var points = Enumerable.Range(0, wide * high).SelectMany(_ => new[] { colour.B, colour.G, colour.R, colour.A }).ToArray();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(wide, high, 96, 96, PixelFormats.Bgra32, null, points, wide * 4)));
        using var made = new MemoryStream();
        encoder.Save(made);
        return made.ToArray();
    }

    [Fact]
    public async Task A_picture_is_copied_smaller_and_its_file_stays_as_it_was()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var file = Path.Combine(root, "a.png");
            var bytes = Drawn(4000, 2500, new PngBitmapEncoder(), Color.FromArgb(255, 200, 40, 40));
            File.WriteAllBytes(file, bytes);
            var backend = new FakeBackend();
            var model = new MainModel(backend);
            await model.ChoosePictureAsync(file);
            Assert.Equal((WindowBack.Picture, true), (model.WindowBack, model.HasPicture));
            Assert.Equal(bytes, File.ReadAllBytes(file));
            var copy = BitmapDecoder.Create(new MemoryStream(backend.KeptWallpaper!), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert.IsType<JpegBitmapDecoder>(copy);
            Assert.Equal((1920, 1200), (copy.Frames[0].PixelWidth, copy.Frames[0].PixelHeight));
            Assert.IsType<ImageBrush>(model.PictureBrush(false));
            Assert.Same(model.PictureBrush(true), model.PictureBrush(true));

            foreach (var (made, why) in new[] { ("no picture"u8.ToArray(), "no PNG, JPEG or BMP"), (bytes[..60], "damaged"), (bytes[..(bytes.Length / 2)], "damaged"), ("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(), "no PNG"), (Huge(bytes), "too large") })
            {
                File.WriteAllBytes(file, made);
                var before = backend.KeptWallpaper;
                await model.ChoosePictureAsync(file);
                Assert.StartsWith("The picture wasn’t taken.", model.PictureState);
                Assert.Contains(why, model.PictureState);
                Assert.Same(before, backend.KeptWallpaper);
            }
            model.RemovePicture();
            Assert.Equal((WindowBack.Windows, false), (model.WindowBack, model.HasPicture));
            Assert.Null(backend.KeptWallpaper);
            Assert.True(File.Exists(file));
        }
        finally { Directory.Delete(root, true); }
    }

    /// Windows itself reads all of these, and leaves empty what is missing.
    [Fact]
    public void A_picture_that_was_cut_off_or_damaged_is_told_from_a_whole_one()
    {
        var noise = new byte[90 * 70 * 4];
        new Random(1).NextBytes(noise);
        foreach (var encoder in new BitmapEncoder[] { new PngBitmapEncoder(), new JpegBitmapEncoder(), new BmpBitmapEncoder() })
        {
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(90, 70, 96, 96, PixelFormats.Bgr32, null, noise, 360)));
            using var made = new MemoryStream();
            encoder.Save(made);
            var bytes = made.ToArray();
            Assert.True(WholePicture.Is(bytes), $"{encoder}");
            // Some phones write more behind it.
            Assert.True(WholePicture.Is([.. bytes, 1, 2, 3]), $"{encoder}");
            foreach (var part in new[] { 8, 20, 60, bytes.Length / 2, bytes.Length - 20 }) Assert.False(WholePicture.Is(bytes.AsSpan(0, part)), $"{encoder}, {part} of {bytes.Length}");
        }
        var png = Drawn(9, 9, new PngBitmapEncoder(), Colors.Red);
        png[png.AsSpan().IndexOf("IDAT"u8) + 8] ^= 1;
        Assert.False(WholePicture.Is(png));
        // The end of a preview inside is not that of the picture.
        Assert.False(WholePicture.Is([0xFF, 0xD8, 0xFF, 0xE1, 0, 6, 1, 2, 0xFF, 0xD9, 0xFF, 0xDA, 0, 2, 1, 2, 3]));
    }

    [Theory]
    [InlineData("Solid")]
    [InlineData("SeeThrough")]
    // Who chooses the picture while it is copied still wants it.
    [InlineData("Picture")]
    public async Task A_background_that_is_chosen_while_a_picture_is_copied_stays(string name)
    {
        var chosen = Enum.Parse<WindowBack>(name);
        var backend = new FakeBackend();
        var model = new MainModel(backend);
        using var go = new ManualResetEventSlim();
        model.CopyPicture = _ => { go.Wait(TimeSpan.FromSeconds(30)); return [1, 2, 3]; };
        var copying = model.ChoosePictureAsync("slow");
        model.WindowBack = chosen;
        go.Set();
        Assert.Equal(chosen == WindowBack.Picture, await copying);
        Assert.Equal((chosen, chosen == WindowBack.Picture), (model.WindowBack, model.HasPicture));
        if (chosen != WindowBack.Picture) Assert.Equal("", model.PictureState);
    }

    [Fact]
    public async Task The_newest_picture_is_taken_when_an_earlier_one_is_slow()
    {
        var backend = new FakeBackend();
        using var slow = new ManualResetEventSlim();
        var model = new MainModel(backend) { CopyPicture = f => { if (f == "slow") slow.Wait(TimeSpan.FromSeconds(30)); return f == "slow" ? [1] : [2]; } };
        var first = model.ChoosePictureAsync("slow");
        Assert.StartsWith("Making a copy", model.PictureState);
        await model.ChoosePictureAsync("quick");
        Assert.StartsWith("OmniGraft made a small copy", model.PictureState);
        slow.Set();
        await first;
        Assert.Equal<byte>([2], backend.KeptWallpaper!);
        Assert.StartsWith("OmniGraft made a small copy", model.PictureState);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Marks_and_bars_are_seen_over_whatever_shines_through_and_told_apart(bool isDark, bool isClear)
    {
        var its = new ResourceDictionary();
        AppColours.Dress(its, isDark, isHighContrast: false, isClear);
        AppColours.Strengthen(its, isDark);
        List<Color> Of(IEnumerable<string> keys) => [.. keys.Select(k => its[k]).OfType<SolidColorBrush>().Select(b => b.Color)];
        var (apps, stripes, limits) = (Of(Enum.GetValues<Provider>().Select(AppColours.KeyOf)), Of(AccountMarks.Colours.Select(AppColours.KeyOf)), Of([AppColours.Fine, AppColours.Amber, AppColours.Red]));
        Assert.Equal((5, 6, isClear ? 3 : 0), (apps.Count, stripes.Count, limits.Count));
        foreach (var under in On(Shade.Worst(Shade.UsualPage(isDark), isDark), isDark))
            Assert.All(apps.Concat(stripes).Concat(limits), c => Assert.True(Contrast(c, under) >= 3, $"{c} on {under}: {Contrast(c, under):0.00}"));
        Assert.All(apps, c => Assert.True(Contrast(c, isDark ? Colors.Black : Colors.White) >= 4.5));
        AreApart(stripes, 15, 7.5);
        AreApart(apps, 20, isClear ? 13.5 : 5);
        if (isClear) AreApart(limits, 20, 15);
    }

    [Theory]
    [InlineData("Sea")]
    [InlineData("Forest")]
    [InlineData("Dusk")]
    [InlineData("Sand")]
    [InlineData("Slate")]
    [InlineData("Original")]
    public async Task Nothing_jumps_when_a_scheme_becomes_own_colours_or_a_theme_file(string name)
    {
        var scheme = Enum.Parse<Scheme>(name);
        var model = new MainModel(new DemoBackend()) { Scheme = scheme };
        var before = Schemes.Of(model.Settings);
        var file = Path.Combine(Path.GetTempPath(), $"omnigraft-test-{Guid.NewGuid():N}{ThemeFile.Ending}");
        try
        {
            if (scheme != Scheme.Original)
            {
                await model.SaveThemeAsync(file);
                var other = new MainModel(new DemoBackend());
                await other.OpenThemeAsync(file);
                Assert.Equal(before, Schemes.Of(other.Settings));
            }
            model.Scheme = Scheme.Own;
            Assert.Equal(before.Accent, Schemes.Of(model.Settings).Accent);
            Assert.StartsWith(scheme == Scheme.Original ? "That of Windows is used" : "Your own accent colour above", model.AccentNote);
            Assert.Equal(before.Page(true) ?? Shade.UsualPage(true), Schemes.Of(model.Settings).Page(true));
            Assert.Equal(before.Page(false) ?? Shade.UsualPage(false), Schemes.Of(model.Settings).Page(false));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task Windows_tells_about_the_battery_saver()
    {
        var told = new TaskCompletionSource();
        WindowPaint.HearSaver(() => told.TrySetResult());
        // It says how things are once at the start, also on a PC without a battery.
        await told.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// The same small file that says it is 60000 points wide and high.
    private static byte[] Huge(byte[] png)
    {
        var its = (byte[])png.Clone();
        foreach (var at in new[] { 16, 20 }) (its[at], its[at + 1], its[at + 2], its[at + 3]) = (0, 0, 0xEA, 0x60);
        var sum = 0xFFFFFFFFu;
        foreach (var b in its.AsSpan(12, 17)) { sum ^= b; for (var i = 0; i < 8; i++) sum = (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320u : sum >> 1; }
        sum = ~sum;
        for (var i = 0; i < 4; i++) its[29 + i] = (byte)(sum >> 24 - 8 * i);
        return its;
    }

    [Fact]
    public void Without_its_copy_a_picture_is_one_colour_and_the_line_says_so()
    {
        var backend = new FakeBackend { KeptWallpaper = [0xFF, 0xD8, 0xFF, 1, 2, 3] };
        var model = new MainModel(backend) { WindowBack = WindowBack.Picture };
        Assert.True(model.HasPicture);
        Assert.Null(model.PictureBrush(false));
        Assert.False(model.HasPicture);
        Assert.Contains("Choose a picture", model.BackNote);
        Assert.Equal(Shade.UsualPage(false), ((SolidColorBrush)WindowPaint.Of(WindowBack.Picture, null, false, false, true, null)!).Color);
    }

    [Fact]
    public void What_is_behind_the_pages_follows_the_choice_and_what_Windows_allows()
    {
        Color? Painted(WindowBack back, Color? page, bool sees) => (WindowPaint.Of(back, page, false, false, sees, null) as SolidColorBrush)?.Color;
        var page = Hex("#EEF4FF");
        Assert.Null(Painted(WindowBack.Windows, null, true));
        Assert.Equal((Shade.Veiled(page), page), (Painted(WindowBack.Windows, page, true), Painted(WindowBack.Windows, page, false)));
        Assert.Equal((Shade.Veiled(page), page), (Painted(WindowBack.SeeThrough, page, true), Painted(WindowBack.SeeThrough, page, false)));
        Assert.Equal((page, Shade.UsualPage(false)), (Painted(WindowBack.Solid, page, true), Painted(WindowBack.Solid, null, true)));
        Assert.Equal("", WindowPaint.WhyNot(isAllowed: true, isSaving: false, isRemote: false, build: 22621));
        Assert.Contains("Transparency effects are off", WindowPaint.WhyNot(false, true, true, 26100));
        Assert.Contains("battery saver", WindowPaint.WhyNot(true, true, false, 26100));
        Assert.Contains("Remote Desktop", WindowPaint.WhyNot(true, false, true, 26100));
        // Windows 10, and the first Windows 11.
        Assert.All([19045, 22000], b => Assert.Contains("This version of Windows", WindowPaint.WhyNot(true, false, false, b)));
        Assert.All([WindowPaint.Of(WindowBack.SeeThrough, null, false, false, true, null), WindowPaint.Of(WindowBack.Windows, page, false, false, true, null), WindowPaint.Of(WindowBack.Picture, null, false, false, false, new ImageBrush())], p => Assert.True(WindowPaint.IsUneven(p)));
        Assert.All([null, WindowPaint.Of(WindowBack.Solid, page, false, false, true, null), WindowPaint.Of(WindowBack.SeeThrough, page, false, false, false, null)], p => Assert.False(WindowPaint.IsUneven(p)));
        var model = new MainModel(new DemoBackend()) { WindowBack = WindowBack.SeeThrough };
        model.TellColours("Because.");
        Assert.Equal("Because.", model.BackNote);
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    private static int BackdropOf(Window window) => DwmGetWindowAttribute(new WindowInteropHelper(window).Handle, 38, out var kind, sizeof(int)) == 0 ? kind : -1;

    [Fact]
    public void Windows_that_are_open_and_those_opened_later_are_painted_and_their_own_background_stays() => TokensWindowTests.OnWindowThread(async () =>
    {
        static Window Open(Action<Window>? with = null)
        {
            var its = new Window { Left = -20_000, Top = 0, Width = 200, Height = 100, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
            with?.Invoke(its);
            its.Show();
            return its;
        }
        var (plain, own) = (Open(), Open(w => w.Background = Brushes.Red));
        Window? later = null;
        var set = new System.Collections.Concurrent.ConcurrentQueue<(nint Window, int Kind, int Value)>();
        var really = WindowPaint.Set;
        WindowPaint.Set = (w, k, v) => { set.Enqueue((w, k, v)); really(w, k, v); };
        int TitleOf(Window w) => set.LastOrDefault(s => s.Window == new WindowInteropHelper(w).Handle && s.Kind == 35).Value;
        try
        {
            WindowPaint.Choose(WindowBack.Solid, Hex("#EEF4FF"), false, false, "", null);
            later = Open();
            await Idle(later);
            Assert.All([plain, later], w => Assert.Equal(Hex("#EEF4FF"), ((SolidColorBrush)w.Background).Color));
            Assert.Same(Brushes.Red, own.Background);
            // As the mini window, whose title bar is that of Windows.
            Assert.All([plain, later, own], w => Assert.Equal(0xFFF4EE, TitleOf(w)));
            WindowPaint.Choose(WindowBack.SeeThrough, null, false, false, "", null);
            var last = Open();
            await Idle(last);
            var kinds = new[] { plain, last }.Select(BackdropOf).ToList();
            last.Close();
            Assert.Equal([3, 3], kinds);
            WindowPaint.Choose(WindowBack.Windows, null, false, false, "", null);
            Assert.Equal(2, BackdropOf(plain));
            Assert.All([plain, own], w => Assert.Equal(-1, TitleOf(w)));
            Assert.All([plain, later], w => Assert.Equal(DependencyProperty.UnsetValue, w.ReadLocalValue(Window.BackgroundProperty)));
            Assert.Same(Brushes.Red, own.Background);
        }
        finally
        {
            WindowPaint.Set = really;
            WindowPaint.Choose(WindowBack.Windows, null, false, false, "", null);
            foreach (var window in new[] { plain, own, later }) window?.Close();
        }
    });

    [Fact]
    public void The_page_has_the_choices_and_says_what_came_of_them_beside_them() => TokensWindowTests.OnWindowThread(async () =>
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        var (model, window, page) = await Settings();
        try
        {
            var (schemes, back) = (page.SchemePart, page.BackPart);
            Assert.Equal(Enum.GetValues<Scheme>().Length, schemes.SchemeChoice.Items.Count);
            Assert.False(schemes.PageLine.IsVisible || schemes.SaveButton.IsEnabled);
            schemes.SchemeChoice.SelectedValue = Scheme.Own;
            await Idle(window);
            Assert.True(schemes.PageLine.IsVisible && schemes.AccentLine.IsVisible && schemes.SaveButton.IsEnabled);
            Assert.False(page.Colours.AccentChoice.IsEnabled);
            schemes.AskColour = _ => Hex("#402060");
            schemes.PageButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(("#402060", "#402060"), (model.OwnPage, schemes.PageBox.Text));
            Assert.Equal(Scheme.Own, schemes.SchemeChoice.SelectedValue);
            schemes.PageBox.Text = "nothing";
            schemes.PageBox.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            Assert.Equal("#402060", schemes.PageBox.Text);
            Assert.Contains("no colour", schemes.PageLine.Note);
            var file = Path.Combine(root, "b" + ThemeFile.Ending);
            schemes.AskWhere = () => file;
            schemes.SaveButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            for (var i = 0; i < 100 && !schemes.FileText.IsVisible; i++) await Task.Delay(20);
            Assert.Contains("Saved as b", schemes.FileText.Text);
            back.AskForPicture = () => Path.Combine(root, "missing.png");
            back.PictureButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            for (var i = 0; i < 100 && !back.PictureText.Text.Contains("wasn’t"); i++) await Task.Delay(20);
            Assert.Contains("wasn’t taken", back.PictureText.Text);
            Assert.False(back.RemoveButton.IsEnabled);
            // Alt and the letter go to the box.
            Assert.All([(schemes.PageLine, schemes.PageBox), (schemes.AccentLine, schemes.AccentBox)], l => Assert.Same(l.Item2, ((Label)l.Item1.Template.FindName("NameLabel", l.Item1)).Target));
            model.TakePicture([1]);
            model.WindowBack = WindowBack.Solid;
            await Idle(window);
            var asked = "";
            back.Confirm = text => { asked = text; return false; };
            back.RemoveButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Contains("can’t be brought back", asked);
            Assert.True(model.HasPicture);
            back.Confirm = _ => true;
            back.RemoveButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.False(model.HasPicture);
        }
        finally { window.Close(); Directory.Delete(root, true); }
    });

    [Fact]
    public void People_find_schemes_and_backgrounds_by_the_words_they_use() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (_, window, page) = await Settings();
        var (model, frame) = await TokensWindowTests.OpenFrame();
        foreach (var (typed, name) in new[]
        {
            ("color scheme", "Colour scheme"), ("custom color", "Colour scheme"), ("palette", "Colour scheme"), ("forest", "Colour scheme"), ("own colours", "Colour scheme"), ("import theme", "Theme file"),
            ("mica", "Window background"), ("acrylic", "Window background"), ("transparent", "Window background"), ("wallpaper", "Your own picture"), ("solid", "Window background"),
        })
        {
            Assert.True(page.Find(typed).Any(f => f.Setting.Name == name), typed);
            Assert.True(new PaletteLines(frame, model).For(typed).Lines.Any(l => l.Name == name), typed);
        }
        frame.Close();
        window.Close();
    });

    [Fact]
    public void A_backup_takes_colours_along_and_never_a_picture()
    {
        App.Settings mine = new() { Scheme = Scheme.Own, OwnPage = "#402060", OwnAccent = "#00AA88", WindowBack = WindowBack.Solid };
        var saved = SettingsBackup.Of(mine, []);
        var back = SettingsBackup.Restored(new(), saved, []);
        Assert.Equal((Scheme.Own, "#402060", "#00AA88", WindowBack.Solid), (back.Scheme, back.OwnPage, back.OwnAccent, back.WindowBack));
        mine.WindowBack = WindowBack.Picture;
        Assert.False(SettingsBackup.Of(mine, []).ContainsKey("WindowBack"));
        saved["WindowBack"] = (int)WindowBack.Picture;
        saved["OwnPage"] = "file://a/b.png";
        back = SettingsBackup.Restored(new() { WindowBack = WindowBack.SeeThrough, OwnPage = "#111111" }, saved, []);
        Assert.Equal(WindowBack.SeeThrough, back.WindowBack);
        // What is wrong in a file leaves the choice of now.
        Assert.Equal("#111111", back.OwnPage);
        Assert.Equal(["Colour scheme: Your own colours → The original", "Your own background: #402060 → None", "Your own accent colour: #00AA88 → None", "Window background: Your own picture → Same as Windows"],
            SettingsBackup.Changes(mine, SettingsBackup.Reset(mine)).Select(c => $"{c.Name}: {c.Text}"));
    }
}
