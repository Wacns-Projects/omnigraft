using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// The font of the windows and the room between their lines.
public sealed partial class LookTests
{
    private const string Words = "How much of each limit is left, in every account: 1,234.56 and 72%";
    private static (double Width, double Height, double Baseline) SizeOf(FontFamily font, double most = 0)
    {
        var text = new TextBlock { Text = Words, FontFamily = font, FontSize = 14, TextWrapping = most > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap };
        text.Measure(new(most > 0 ? most : double.PositiveInfinity, double.PositiveInfinity));
        return (text.DesiredSize.Width, text.DesiredSize.Height, text.BaselineOffset);
    }

    [Fact]
    public void Every_font_has_lines_as_high_as_the_original_and_text_that_is_no_wider() => TokensWindowTests.OnWindowThread(() =>
    {
        var usual = SizeOf(AppFont.Usual);
        var fonts = AppFont.Installed();
        Assert.True(fonts.Count > 10, $"Only {fonts.Count} fonts");
        foreach (var font in fonts)
            foreach (var (space, times) in new[] { (LineSpace.Normal, 1.0), (LineSpace.Wide, 1.2), (LineSpace.ExtraWide, 1.4) })
            {
                var its = SizeOf(AppFont.Make(font, space)!);
                Assert.True(Math.Abs(its.Height - usual.Height * times) < 0.6, $"{font} {space}: {its.Height} high and not {usual.Height * times}");
                Assert.True(its.Width <= usual.Width * 1.08, $"{font}: {its.Width} wide, and the original {usual.Width}");
                // The room is above and below alike.
                Assert.True(Math.Abs(its.Baseline - usual.Baseline - usual.Height * (times - 1) / 2) < 0.6, $"{font} {space}: letters stand at {its.Baseline}");
            }
        Assert.Null(AppFont.Make("", LineSpace.Normal));
        Assert.Equal(usual.Width, SizeOf(AppFont.Make("", LineSpace.Wide)!).Width, 0.1);
        return Task.CompletedTask;
    });

    [Fact]
    public void Symbols_are_not_offered_as_a_font_for_text() => TokensWindowTests.OnWindowThread(() =>
    {
        var offered = AppFont.Installed();
        foreach (var symbols in new[] { "Webdings", "Wingdings", "Symbol", "Marlett", "Segoe MDL2 Assets", "Segoe Fluent Icons" }) Assert.DoesNotContain(symbols, offered);
        foreach (var font in AppFont.Suggested) Assert.Contains(font, offered);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_font_and_the_lines_change_at_once_and_one_button_puts_both_back() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window, page) = await Settings();
        var box = page.FontPart;
        TextBlock Line() => TokensWindowTests.Inside<TextBlock>(page).First(t => t.Text.StartsWith("Small text like this"));
        TextBlock Icon() => TokensWindowTests.Inside<TextBlock>(page).First(t => t.IsVisible && t.FontFamily.Source?.Contains("Fluent Icons") == true);
        // Nothing is set as long as nothing was chosen.
        Assert.Equal((DependencyProperty.UnsetValue, false, false), (window.ReadLocalValue(Control.FontFamilyProperty), model.HasOwnText, box.BackButton.IsEnabled));
        var (height, icon, family) = (Line().ActualHeight, Icon().ActualHeight, Icon().FontFamily.Source);
        for (var i = 0; i < 200 && box.FontChoice.Items.Count < 10; i++) await Task.Delay(50);
        var names = box.FontChoice.Items.Cast<FontLine>().ToList();
        Assert.Equal(["", .. AppFont.Suggested], names.Where(n => n.Group == "Suggested").Select(n => n.Name));
        Assert.Equal(names.Select(n => n.Name).Distinct().Count(), names.Count);
        // Filling the list chose nothing.
        Assert.Equal(("", ""), (model.Settings.Font, box.FontChoice.SelectedValue));

        box.FontChoice.SelectedValue = "Verdana";
        box.SpaceChoice.SelectedValue = LineSpace.ExtraWide;
        await Idle(window);
        Assert.Equal(("Verdana", LineSpace.ExtraWide, true), (model.Settings.Font, model.Settings.LineSpace, box.BackButton.IsEnabled));
        Assert.StartsWith("Verdana", Line().FontFamily.FamilyMaps[0].Target);
        Assert.InRange(Line().ActualHeight / height, 1.35, 2.9);
        Assert.Equal((icon, family), (Icon().ActualHeight, Icon().FontFamily.Source));

        // Another settings page finds the choice before the list is there.
        var other = names.First(n => n.Group != "Suggested").Name;
        model.Font = other;
        var again = new SettingsPage(model);
        await Idle(window);
        Assert.Equal((other, other), (again.FontPart.FontChoice.SelectedValue, model.Settings.Font));
        // Nor does it choose another one when the list comes.
        var second = new PageWindow(again) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        second.Show();
        for (var i = 0; i < 200 && again.FontPart.FontChoice.Items.Count < 10; i++) await Task.Delay(50);
        await Idle(second);
        Assert.Equal((other, other), (again.FontPart.FontChoice.SelectedValue, model.Settings.Font));
        second.Close();

        window.Activate();
        box.BackButton.Focus();
        box.BackButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Idle(window);
        Assert.Equal(("", LineSpace.Normal, false, "", DependencyProperty.UnsetValue), (model.Settings.Font, model.Settings.LineSpace, box.BackButton.IsEnabled, box.FontChoice.SelectedValue, window.ReadLocalValue(Control.FontFamilyProperty)));
        Assert.Equal(height, Line().ActualHeight);
        window.Close();
    });

    [Fact]
    public void A_window_that_opens_later_a_tooltip_and_a_menu_have_the_font_too() => TokensWindowTests.OnWindowThread(async () =>
    {
        AppFont.Choose("Cambria", LineSpace.Wide);
        var text = new TextBlock { Text = Words, TextWrapping = TextWrapping.Wrap };
        var window = new Window { Left = -20_000, Top = 0, Width = 300, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Content = text };
        window.Show();
        await Idle(window);
        bool Has(FontFamily font) => font.FamilyMaps.Count == 1 && font.FamilyMaps[0].Target.StartsWith("Cambria");
        Assert.True(Has(text.FontFamily));
        var tip = new ToolTip { Content = "Tip", PlacementTarget = text, IsOpen = true };
        var menu = new ContextMenu { PlacementTarget = text, Items = { new MenuItem { Header = "One" } }, IsOpen = true };
        for (var i = 0; i < 40 && !(Has(tip.FontFamily) && Has(menu.FontFamily)); i++) await Task.Delay(50);
        Assert.True(Has(tip.FontFamily) && Has(((MenuItem)menu.Items[0]).FontFamily));
        (tip.IsOpen, menu.IsOpen) = (false, false);
        // The picture for others is the same whatever a person reads best.
        var card = new ShareCard();
        window.Content = card;
        await Idle(window);
        Assert.Equal(AppFont.Usual.Source, card.FontFamily.Source);
        window.Close();
    });

    [Fact]
    public void Two_lines_stay_two_lines_when_they_are_higher() => TokensWindowTests.OnWindowThread(async () =>
    {
        var text = new TextBlock { Text = string.Join(" ", Enumerable.Repeat(Words, 5)), FontSize = 14, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
        AppFont.SetMost(text, 40);
        var window = new Window { Left = -20_000, Top = 0, Width = 300, Height = 300, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Content = new StackPanel { Children = { text } } };
        window.Show();
        await Idle(window);
        var line = SizeOf(AppFont.Usual).Height;
        Assert.Equal(2, Math.Round(text.ActualHeight / line));
        AppFont.Choose("", LineSpace.ExtraWide);
        await Idle(window);
        Assert.Equal((56, 2), (Math.Round(text.MaxHeight), Math.Round(text.ActualHeight / line / 1.4)));
        window.Close();
        var dot = new System.Windows.Shapes.Ellipse();
        AppFont.SetBeside(dot, 12);
        window = new Window { Left = -20_000, Top = 0, Width = 300, Height = 300, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Content = dot };
        window.Show();
        await Idle(window);
        Assert.Equal(3, dot.RenderTransform.Value.OffsetY);
        AppFont.Choose("", LineSpace.Normal);
        Assert.True(dot.RenderTransform.Value.IsIdentity);
        window.Close();
        // Any other line of its own height would be cut in half.
        Assert.DoesNotContain(Directory.GetFiles(Source(), "*.xaml"), f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), @"<TextBlock[^>]*\bMaxHeight="));
    });

    [Fact]
    public void The_small_window_goes_back_to_its_place_after_higher_lines_and_a_question_stays_on_the_screen() => TokensWindowTests.OnWindowThread(async () =>
    {
        TextSize.Scale = 1;
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        model.MiniLimits = MiniLimits.Choices(model).Take(4).Select(c => c.Limit).ToList();
        var room = ScreenNow.All()[0].Room;
        model.MiniPlace = MiniPlace.Of(room.Left + 40, room.Top + 40, 300, 0);
        var mini = new MiniWindow(model);
        mini.Open();
        await Idle(mini);
        // Exactly on the lower edge: too far down first, from where it comes back as far as it has to.
        model.MiniPlace = MiniPlace.Of(room.Left + 40, room.Bottom - 20, 300, 0);
        mini.Place();
        await Idle(mini);
        model.MiniPlace = MiniPlace.Of(BoxOf(mini).Left, BoxOf(mini).Top, 300, 0);
        mini.Place();
        await Idle(mini);
        var (saved, box) = (model.MiniPlace, BoxOf(mini));
        Assert.Equal((saved!.Left, saved.Top), (box.Left, box.Top));
        Assert.InRange(box.Bottom, room.Bottom - 10, room.Bottom);
        var ask = new AskWindow(AskModel.Of(AskModelTests.Request("Bash", new { command = string.Join('\n', Enumerable.Range(0, 200)) }), () => "work")!, 0);
        ask.Show();
        await Idle(ask);
        model.LineSpace = LineSpace.ExtraWide;
        // Longer than it waits before it notes where the person put it.
        await Task.Delay(3000);
        await Idle(mini);
        Assert.True(BoxOf(mini).Height > box.Height + 10, $"{BoxOf(mini).Height} high, and before {box.Height}");
        IsInside(mini);
        IsInside(ask);
        Assert.Equal(saved, model.MiniPlace);
        model.LineSpace = LineSpace.Normal;
        await Task.Delay(3000);
        await Idle(mini);
        Assert.Equal((saved, box), (model.MiniPlace, BoxOf(mini)));
        IsInside(ask);
        ask.Close();
        mini.Close();
    });

    [Theory]
    [InlineData(nameof(Place.Usage))]
    [InlineData(nameof(Place.Subscriptions))]
    public void A_page_in_a_window_of_its_own_follows_the_form_of_numbers_the_font_and_the_lines(string name) => TokensWindowTests.OnWindowThread(async () =>
    {
        var place = Enum.Parse<Place>(name);
        var (model, main) = await TokensWindowTests.OpenFrame();
        var own = main.OpenOut(place)!;
        List<string> Texts() => [.. TokensWindowTests.Inside<TextBlock>(own).Where(t => t.IsVisible).Select(t => t.Text)];
        async Task Settle() { for (var i = 0; i < 20; i++) { await Task.Delay(50); await Idle(own); } }
        List<string> before = [];
        for (var i = 0; i < 100 && (i < 10 || before.Count == 0); i++)
        {
            await Task.Delay(100);
            await Idle(own);
            before = [.. Texts().SelectMany(t => GermanNumber().Matches(t).Select(m => m.Value))];
        }
        Assert.True(before.Count > 0, $"{place} shows no number");
        TextBlock Heading() => TokensWindowTests.Inside<TextBlock>(own).First(t => t.IsVisible && t.Text == own.Page.Title);
        var (title, height, box) = (own.Title, Heading().ActualHeight, BoxOf(own));

        model.NumberForm = NumberForm.CommaPoint;
        await Settle();
        var after = Texts();
        foreach (var number in before) Assert.True(after.Any(t => t.Contains(English(number))), $"{place}: {number} became none of {string.Join(" | ", after.Where(t => t.Any(char.IsDigit)))}");
        (model.Font, model.LineSpace) = ("Verdana", LineSpace.ExtraWide);
        await Settle();
        Assert.StartsWith("Verdana", Heading().FontFamily.FamilyMaps[0].Target);
        Assert.InRange(Heading().ActualHeight / height, 1.35, 1.45);
        // Its size is the person's, so the window stays where it is.
        Assert.Equal((title, box), (own.Title, BoxOf(own)));

        // Back in the main window, and out again in a new one, the page has them too.
        own.Close();
        await Idle(main);
        Assert.StartsWith("Verdana", main.Page.FontFamily.FamilyMaps[0].Target);
        own = main.OpenOut(place)!;
        await Settle();
        Assert.StartsWith("Verdana", Heading().FontFamily.FamilyMaps[0].Target);
        model.PutTextBack();
        await Settle();
        Assert.Equal((AppFont.Usual.Source, height), (Heading().FontFamily.Source, Heading().ActualHeight));
        own.Close();
        main.Close();
    }, "de-DE", minutes: 2);

    [Fact]
    public void One_damaged_font_is_left_out_and_the_others_stay() => TokensWindowTests.OnWindowThread(() =>
    {
        var measure = AppFont.Measure;
        try
        {
            // What .NET says of a font file with wrong parts.
            AppFont.Measure = font => font.Source == "Arial" ? throw new FileFormatException() : measure(font);
            Assert.Equal(["Cambria", "Verdana"], AppFont.Installed([new("Verdana"), new("Arial"), new("Cambria")]));
            // One that was chosen can get damaged later. The window then has the original.
            Assert.Equal(AppFont.Usual.Source, AppFont.Make("Arial", LineSpace.Wide)!.FamilyMaps[0].Target);
            Assert.True(AppFont.IsOfFont(new FileFormatException()));
            Assert.False(AppFont.IsOfFont(new OutOfMemoryException()));
        }
        finally { AppFont.Measure = measure; }
        return Task.CompletedTask;
    });

    [Fact]
    public void A_list_of_fonts_that_failed_is_looked_for_again() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (find, looking) = (FontBox.Find, FontBox.looking);
        try
        {
            var times = 0;
            FontBox.looking = null;
            FontBox.Find = () => ++times == 1 ? throw new FileFormatException() : ["Some font"];
            var (model, window, page) = await Settings();
            for (var i = 0; i < 100 && (times == 0 || FontBox.looking is not null); i++) await Task.Delay(20);
            Assert.Equal((1, null), (times, FontBox.looking));
            Assert.DoesNotContain(page.FontPart.FontChoice.Items.Cast<FontLine>(), l => l.Name == "Some font");
            var again = new SettingsPage(model);
            window.Content = again;
            for (var i = 0; i < 100 && !again.FontPart.FontChoice.Items.Cast<FontLine>().Any(l => l.Name == "Some font"); i++) await Task.Delay(20);
            Assert.Contains(again.FontPart.FontChoice.Items.Cast<FontLine>(), l => l.Name == "Some font");
            Assert.Equal(2, times);
            window.Close();
        }
        finally { (FontBox.Find, FontBox.looking) = (find, looking); }
    });

    [Fact]
    public void Every_mark_beside_a_first_line_goes_down_with_it()
    {
        var bare = new List<string>();
        foreach (var file in Directory.GetFiles(Source(), "*.xaml"))
            foreach (System.Text.RegularExpressions.Match mark in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"<TextBlock\b[^>]*Style=""\{StaticResource Glyph\}""[^>]*>"))
            {
                // Without an alignment it stands at the top as well.
                var isAtTop = mark.Value.Contains("VerticalAlignment=\"Top\"") || mark.Value.Contains("DockPanel.Dock=\"Left\"") && !mark.Value.Contains("VerticalAlignment=");
                // The bell stands in the middle of the place of a square, and not beside a line.
                if (isAtTop && !mark.Value.Contains("AppFont.Beside=") && !mark.Value.Contains("x:Name=\"Bell\"")) bare.Add($"{Path.GetFileName(file)}: {mark.Value}");
            }
        Assert.True(bare.Count == 0, string.Join('\n', bare));
    }

    [Fact]
    public void Wide_fonts_and_high_lines_cut_off_no_text_that_was_whole() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window) = await TokensWindowTests.OpenFrame();
        foreach (var width in new[] { 1100, 480 })
        {
            window.Width = width;
            foreach (var place in Enum.GetValues<Place>())
            {
                window.GoTo(place);
                HashSet<string> Cut() => [.. TokensWindowTests.Inside<TextBlock>(window).Where(t => t.IsVisible && t.TextTrimming == TextTrimming.None && LayoutInformation.GetLayoutClip(t) is not null).Select(t => t.Text)];
                async Task Settle() { for (var i = 0; i < 8; i++) { await Task.Delay(50); await Idle(window); } }
                model.PutTextBack();
                await Settle();
                var before = Cut();
                foreach (var (font, space) in new[] { ("Verdana", LineSpace.ExtraWide), ("Comic Sans MS", LineSpace.Wide), ("Courier New", LineSpace.Normal) })
                {
                    (model.Font, model.LineSpace) = (font, space);
                    await Settle();
                    Assert.True(Cut().Except(before).ToList() is { Count: 0 }, $"{place}, {width} wide, {font} {space}: {string.Join(" | ", Cut().Except(before))}");
                }
            }
        }
        window.Close();
    }, minutes: 3);

    [Fact]
    public void A_font_that_was_removed_gives_the_original_and_is_remembered()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "settings.json"), """{"Font":"Gone Sans","LineSpace":88,"Rings":true}""");
            var model = new MainModel(new FakeBackend { SettingsIn = root });
            Assert.Equal(("", LineSpace.Normal, "Gone Sans", true, true), (model.Font, model.LineSpace, model.Settings.Font, model.Settings.Rings, model.HasOwnText));
            model.LineSpace = LineSpace.Wide;
            Assert.Equal("Gone Sans", model.Settings.Font);
            model.PutTextBack();
            Assert.Equal(("", LineSpace.Normal, false), (model.Settings.Font, model.Settings.LineSpace, model.HasOwnText));
            File.WriteAllText(Path.Combine(root, "settings.json"), """{"Font":null}""");
            Assert.Equal(("", false), (new MainModel(new FakeBackend { SettingsIn = root }) is var none ? none.Font : "?", none.HasOwnText));
        }
        finally { Directory.Delete(root, true); }
    }
}
