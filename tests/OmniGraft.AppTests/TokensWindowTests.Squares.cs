using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static List<string> SquaresIn(DependencyObject part) => Inside<AccountMark>(part).Where(m => m.IsVisible).Select(m => $"{m.Sign}|{m.Stripe}").Distinct().ToList();

    [Fact]
    public void The_square_of_an_account_is_the_same_everywhere() => OnWindowThread(async () =>
    {
        var backend = new DemoBackend { HasMarks = true };
        var (model, window) = await OpenFrame(backend);
        var row = model.Rows.Single(r => r.Account is { Provider: Provider.Claude, Name: "work" });
        const string its = "CL|Ochre";
        window.Accounts.Choose(row);
        await Settle(window);
        Assert.Equal(its, Assert.Single(SquaresIn(window.Accounts.Pane)));
        Assert.Contains(its, SquaresIn(window.Accounts));
        // One without a choice is as it was.
        Assert.Contains("D|", SquaresIn(window.Accounts));
        foreach (var place in new[] { Place.Conversations, Place.Agents })
        {
            var page = window.Go(place);
            await Until(window, () => SquaresIn(page).Contains(its));
        }
        window.Close();
        foreach (var other in new Window[] { new TrayPanel(model, () => { }), new MiniWindow(model) })
        {
            (other.Left, other.Top, other.ShowActivated) = (-20_000, 0, false);
            other.Show();
            await Settle(other);
            Assert.Contains(its, SquaresIn(other));
            other.Close();
        }
    });

    [Fact]
    public void The_small_window_shows_a_new_square_at_once()
    {
        MiniAccount Of(string letter, string? colour) => new(Provider.Claude, letter, colour, "Claude work", [], "", "");
        Assert.NotEqual(Of("W", null), Of("CL", null));
        Assert.NotEqual(Of("W", null), Of("W", "Teal"));
        Assert.Equal(Of("W", "Teal"), Of("W", "Teal"));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void A_square_keeps_the_colour_of_its_app_and_cuts_no_sign(double side) => OnWindowThread(async () =>
    {
        var mark = new AccountMark { Side = side, DataContext = new { Provider = Provider.ChatGpt, Letter = "👨‍👩‍👧‍👦WW", Colour = "Pink" } };
        var window = new Window { Content = new Grid { Children = { mark } }, Left = -20_000, Top = 0, Width = 300, Height = 200, ShowActivated = false, ShowInTaskbar = false };
        AppColours.Dress(window.Resources, isDark: false, isHighContrast: false);
        window.Show();
        await Settle(window);
        var tile = Inside<Border>(mark).First();
        Color Fill(Border of) => ((SolidColorBrush)of.Background).Color;
        Color Named(string key) => ((SolidColorBrush)window.Resources[key]).Color;
        Assert.Equal(Named(AppColours.KeyOf(Provider.ChatGpt)), Fill(tile));
        Assert.Equal("Pink", mark.Stripe);
        Assert.Equal(Named(AppColours.KeyOf("Pink")), Fill(Inside<Border>(mark).Last()));
        var sign = Inside<TextBlock>(mark).Single();
        var box = sign.TransformToAncestor(mark).TransformBounds(new(0, 0, sign.ActualWidth, sign.ActualHeight));
        Assert.True(box.Left >= 0 && box.Right <= side + 0.1 && box.Top >= -0.1 && box.Bottom <= tile.ActualHeight + 0.1, $"{box} in {tile.ActualHeight}");
        Assert.InRange(tile.ActualHeight, 10, side - 5);
        // Colours of apps and accounts would all be one there, so the sign alone tells.
        AppColours.Dress(window.Resources, isDark: false, isHighContrast: true);
        await Settle(window);
        Assert.Null(mark.Stripe);
        Assert.Equal(side, tile.ActualHeight, 0.1);
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_stripe_can_be_seen_on_the_page_and_told_from_the_others(bool isDark)
    {
        var its = new ResourceDictionary();
        AppColours.Dress(its, isDark, isHighContrast: false);
        var all = AccountMarks.Colours.Select(c => ((SolidColorBrush)its[AppColours.KeyOf(c)]).Color).ToList();
        Assert.Equal(6, all.Distinct().Count());
        // The page and a card on it.
        foreach (var under in isDark ? new[] { Color.FromRgb(0x20, 0x20, 0x20), Color.FromRgb(0x2B, 0x2B, 0x2B) } : [Color.FromRgb(0xF3, 0xF3, 0xF3), Color.FromRgb(0xFB, 0xFB, 0xFB)])
            Assert.All(all, c => Assert.True(ContrastOf(c, under) >= 3, $"{c} on {under}: {ContrastOf(c, under):0.00}"));
        // Told apart by most people, and by those who see little or no red, green or blue.
        foreach (var (sight, seen) in Sights)
        {
            var points = all.Select(c => InOklab(seen, c)).ToList();
            for (var i = 0; i < points.Count; i++)
                for (var j = 0; j < i; j++)
                    Assert.True((points[i] - points[j]).Length * 100 is var apart && apart >= (sight == "all" ? 15 : 7.5), $"{AccountMarks.Colours[i]} and {AccountMarks.Colours[j]}, {sight}: {apart:0.0}");
        }
    }

    /// What is left of red, green and blue light for each, after Machado, Oliveira and Fernandes (2009).
    internal static readonly (string, double[])[] Sights =
    [
        ("all", [1, 0, 0, 0, 1, 0, 0, 0, 1]),
        ("no red", [0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998]),
        ("no green", [0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881]),
        ("no blue", [1.255528, -0.076749, -0.178779, -0.078411, 0.930809, 0.147602, 0.004733, 0.691367, 0.303900]),
    ];

    /// Where equal steps look about equally far apart.
    internal static System.Windows.Media.Media3D.Vector3D InOklab(double[] seen, Color colour)
    {
        static double Light(byte of) => of / 255.0 is var c && c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        double[] all = [Light(colour.R), Light(colour.G), Light(colour.B)];
        double[] its = [.. Enumerable.Range(0, 3).Select(r => Math.Clamp(Enumerable.Range(0, 3).Sum(c => seen[r * 3 + c] * all[c]), 0, 1))];
        var (l, m, s) = (Math.Cbrt(0.4122214708 * its[0] + 0.5363325363 * its[1] + 0.0514459929 * its[2]), Math.Cbrt(0.2119034982 * its[0] + 0.6806995451 * its[1] + 0.1073969566 * its[2]), Math.Cbrt(0.0883024619 * its[0] + 0.2817188376 * its[1] + 0.6299787005 * its[2]));
        return new(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    [Fact]
    public void Initials_and_a_colour_are_chosen_with_the_square_in_view() => OnWindowThread(async () =>
    {
        var backend = Four();
        var (model, window) = await OpenFrame(backend);
        var row = model.Rows.Single(r => r.Name == "one");
        var (dialog, _, save) = await DetailsFor(model, row);
        var (initials, colour, preview) = ((TextBox)dialog.FindName("InitialsBox"), (ComboBox)dialog.FindName("ColourChoice"), (AccountMark)dialog.FindName("Preview"));
        Assert.Equal(("", "None", "O|"), (initials.Text, $"{colour.SelectedItem}", $"{preview.Sign}|{preview.Stripe}"));
        Assert.Equal(["None", .. AccountMarks.Colours], colour.Items.Cast<Choice<string>>().Select(c => c.Value));
        initials.Text = " שלום";
        colour.SelectedValue = "Violet";
        await Settle(dialog);
        Assert.Equal("של|Violet", $"{preview.Sign}|{preview.Stripe}");
        Assert.Equal("O", row.Letter);
        backend.MarkProblem = new GraftException("marks.json can’t be read.");
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => ((TextBlock)dialog.FindName("Problem")).IsVisible);
        backend.MarkProblem = null;
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => !dialog.IsVisible);
        Assert.Equal(("של", "Violet"), (row.Letter, row.Colour));
        await Settle(window);
        Assert.Contains("של|Violet", SquaresIn(window.Accounts));
        window.Close();
    });

    [Fact]
    public void Marks_that_were_not_read_are_not_lost_by_a_change_of_the_other() => OnWindowThread(async () =>
    {
        var backend = Four();
        var (model, window) = await OpenFrame(backend);
        var row = model.Rows.Single(r => r.Name == "one");
        var (dialog, _, save) = await DetailsFor(model, row);
        // The file is put right while the dialog is open, which shows neither.
        backend.SavedMarks["one"] = ("NW", "Teal");
        ((ComboBox)dialog.FindName("ColourChoice")).SelectedValue = "Pink";
        var shown = 0;
        model.UsageShown += () => shown++;
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => !dialog.IsVisible);
        Assert.Equal(("NW", "Pink"), (row.Account.Initials, row.Account.Colour));
        // The small window and the icons by the clock hear of it at once.
        Assert.True(shown > 0);
        window.Close();
    });

    [Fact]
    public void A_session_in_the_list_gets_a_new_square_at_once()
    {
        var home = new Account { Provider = Provider.Claude, Name = "work", DataDir = "X:work" };
        var agent = new Agent(home, "s", AgentState.Idle, null);
        var row = new AgentRow(agent);
        row.Show(agent, 1, true, AppTests.Now, "");
        var changes = 0;
        row.PropertyChanged += (_, _) => changes++;
        row.Show(agent, 1, true, AppTests.Now, "");
        Assert.Equal(0, changes);
        agent = agent with { Home = home with { Colour = "Teal" } };
        row.Show(agent, 1, true, AppTests.Now, "");
        Assert.Equal((1, "Teal"), (changes, row.Colour));
        agent = agent with { Home = home with { Colour = "Teal", Initials = "NW" } };
        row.Show(agent, 1, true, AppTests.Now, "");
        Assert.Equal((2, "NW"), (changes, row.Letter));
    }

    [Fact]
    public void The_icon_by_the_clock_has_the_first_of_the_initials_when_it_is_a_letter()
    {
        AccountRow Row(string name, string? initials) => new(new Account { Provider = Provider.Claude, Name = name, DataDir = "X:" + name, Initials = initials }, true);
        Assert.Equal(["N", "W", "ש"], MainModel.MarksOf([Row("work", "nw"), Row("work2", "🏠"), Row("a", "של")]));
        // An accent of its own goes with its letter.
        Assert.Equal(["E\u0301", "O\u0308"], MainModel.MarksOf([Row("work", "e\u0301a"), Row("o\u0308l", null)]));
    }

    [Fact]
    public void A_statement_above_the_list_shows_its_account_and_keeps_the_keyboard() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame();
        var page = window.Accounts;
        List<Button> Lines() => Inside<Button>(page.List).Where(b => b.IsVisible && b.DataContext is StripLine).ToList();
        Assert.Equal(2, Lines().Count);
        Assert.StartsWith("Runs out first: Claude work, 5-hour limit about ", System.Windows.Automation.AutomationProperties.GetName(Lines()[1]));
        Lines()[1].Focus();
        // New figures don't make a new button.
        await model.RefreshAsync();
        await Settle(window);
        Assert.Same(Lines()[1], HeldIn(window));
        Lines()[1].RaiseEvent(new(ButtonBase.ClickEvent));
        await Settle(window);
        Assert.Equal(("work", Provider.Claude), (page.Chosen!.Name, page.Chosen.Provider));
        Assert.True(page.Pane.IsKeyboardFocusWithin || Inside<UIElement>(page.Pane).Contains(HeldIn(window)));
        window.Close();
    });
}
