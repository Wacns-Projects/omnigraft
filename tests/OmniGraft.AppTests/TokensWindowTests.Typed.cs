using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

/// What is typed and not saved yet, while something else renews the window: here a refresh that is due, which reads the list of accounts.
public sealed partial class TokensWindowTests
{
    private static async Task<(MainModel Model, MainWindow Window, SettingsPage Page)> Typing()
    {
        var model = await Demo();
        model.Scheme = Scheme.Own;
        (model.OwnPage, model.OwnAccent, model.WarnOfWords) = ("#402060", "#1E6FC4", "deploy");
        var window = await OpenSmall(model);
        window.Go(Place.Settings);
        await Settle(window);
        return (model, window, window.SettingsHere);
    }

    private static (TextBox Box, Func<string> Get, Action<string> FromOutside, string Typed, string Next) BoxOf(string name, MainModel model, SettingsPage page) => name switch
    {
        "words" => (page.WordsBox, () => model.WarnOfWords, its => model.Settings.WarnOfWords = its, "deploy\r\nrelea", "publish"),
        "background" => (page.SchemePart.PageBox, () => model.OwnPage, its => model.Settings.OwnPage = its, "#1020", "#203040"),
        _ => (page.SchemePart.AccentBox, () => model.OwnAccent, its => model.Settings.OwnAccent = its, "#1020", "#A03040"),
    };

    [Theory]
    [InlineData("words")]
    [InlineData("background")]
    [InlineData("accent")]
    public void What_is_being_typed_stays_over_a_refresh(string name) => OnWindowThread(async () =>
    {
        var (model, window, page) = await Typing();
        page.Choose(name == "words" ? page.Agents : page.Look);
        await Settle(window);
        var (box, get, fromOutside, typed, next) = BoxOf(name, model, page);
        var before = box.Text;
        Assert.Equal(get(), before);
        box.Focus();
        box.Text = typed;
        await model.LoadAsync();
        await Settle(window);
        Assert.Equal((typed, before), (box.Text, get()));
        // Also when it is something else by now, and time and again.
        fromOutside(next);
        for (var i = 0; i < 3; i++) await model.LoadAsync();
        Assert.Equal((typed, next), (box.Text, get()));
        // All others follow.
        foreach (var other in new[] { "words", "background", "accent" }.Where(o => o != name).Select(o => BoxOf(o, model, page)))
        {
            other.FromOutside(other.Next);
            await model.LoadAsync();
            Assert.Equal(other.Next, other.Box.Text);
        }
        window.Close();
    });

    /// A new box gets the same.
    [Fact]
    public void Every_box_that_is_handed_over_when_it_is_left_keeps_what_is_typed()
    {
        var folder = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (!System.IO.File.Exists(System.IO.Path.Combine(folder.FullName, "CHANGELOG.md"))) folder = folder.Parent!;
        var files = System.IO.Directory.GetFiles(System.IO.Path.Combine(folder.FullName, "src", "OmniGraft.App"), "*.xaml");
        Assert.Contains(files, f => System.IO.File.ReadAllText(f).Contains("{local:Typed "));
        // Either with each letter, or never, or with Typed.
        var boxes = files.SelectMany(f => System.Text.RegularExpressions.Regex.Matches(System.IO.File.ReadAllText(f), @"<TextBox\s[^>]*?\sText=""(\{Binding [^""]*)""").Select(m => m.Groups[1].Value)).ToList();
        Assert.True(boxes.Count > 5);
        Assert.DoesNotContain(boxes, b => !b.Contains("PropertyChanged") && !b.Contains("Mode=One"));
    }

    [Fact]
    public void What_was_typed_is_saved_afterwards_and_the_box_follows_again() => OnWindowThread(async () =>
    {
        var (model, window, page) = await Typing();
        page.Choose(page.Agents);
        await Settle(window);
        page.WordsBox.Focus();
        page.WordsBox.Text = " release ";
        await model.LoadAsync();
        Assert.True(TypedText.IsIn(window));
        // Leaving the category hands it over, and what is saved stands in the box.
        page.Choose(page.Look);
        await Settle(window);
        Assert.Equal(("release", "release"), (model.WarnOfWords, page.WordsBox.Text));
        Assert.False(TypedText.IsIn(window));
        model.Settings.WarnOfWords = "publish";
        await model.LoadAsync();
        Assert.Equal("publish", page.WordsBox.Text);

        // One that isn't taken gives way to the one that stays, also after a refresh.
        var box = page.SchemePart.PageBox;
        box.Focus();
        box.Text = "blue-ish";
        await model.LoadAsync();
        Assert.Equal("blue-ish", box.Text);
        box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        Assert.Equal(("#402060", "#402060"), (box.Text, model.OwnPage));
        Assert.Contains("is no colour", model.OwnPageNote);
        model.Settings.OwnPage = "#203040";
        await model.LoadAsync();
        Assert.Equal("#203040", box.Text);
        window.Close();
    });

    [Fact]
    public void Typing_that_is_taken_back_shows_what_came_meanwhile_and_does_not_undo_it() => OnWindowThread(async () =>
    {
        var (model, window, page) = await Typing();
        page.Choose(page.Agents);
        await Settle(window);
        page.WordsBox.Focus();
        page.WordsBox.Text = "deployed";
        model.Settings.WarnOfWords = "publish";
        await model.LoadAsync();
        Assert.Equal("deployed", page.WordsBox.Text);
        page.WordsBox.Text = "deploy";
        await Idle(window);
        Assert.Equal("publish", page.WordsBox.Text);
        page.Choose(page.Look);
        await Settle(window);
        Assert.Equal(("publish", false), (model.WarnOfWords, TypedText.IsIn(window)));
        window.Close();
    });

    /// The box is left before it had the time to catch up.
    [Fact]
    public void Typing_that_is_taken_back_and_left_at_once_does_not_undo_what_came_meanwhile() => OnWindowThread(async () =>
    {
        var (model, window, page) = await Typing();
        page.Choose(page.Agents);
        await Settle(window);
        page.WordsBox.Focus();
        page.WordsBox.Text = "deployed";
        model.Settings.WarnOfWords = "publish";
        await model.LoadAsync();
        page.WordsBox.Text = "deploy";
        page.WordsBox.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        Assert.Equal("publish", model.WarnOfWords);
        await Idle(window);
        Assert.Equal(("publish", "publish", false), (page.WordsBox.Text, model.WarnOfWords, TypedText.IsIn(window)));
        // Typing goes on as before.
        page.WordsBox.Text = "release";
        page.WordsBox.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        Assert.Equal("release", model.WarnOfWords);
        window.Close();
    });

    /// In a list, where each line has a box of its own.
    [Fact]
    public void A_name_that_is_being_typed_in_a_list_stays_too() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var dialog = new LimitsDialog(model) { Left = -20_000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
        dialog.Show();
        await Idle(dialog);
        var box = Inside<TextBox>(dialog).First();
        var line = (LimitLine)box.DataContext;
        var name = line.Label;
        Assert.Equal(name, box.Text);
        box.Focus();
        box.Text = " Mine ";
        // Tells every binding of the line to read its value again.
        line.Place(null, null);
        Assert.Equal((" Mine ", name), (box.Text, line.Label));
        // The box is used for another line, which has a name of its own.
        var other = Inside<TextBox>(dialog).Select(b => (LimitLine)b.DataContext).First(l => l.Label != name);
        box.DataContext = other;
        Assert.Equal(other.Label, box.Text);
        box.DataContext = line;
        box.Text = " Mine ";
        box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        Assert.Equal(("Mine", "Mine"), (box.Text, line.Label));
        dialog.Close();
    });

    /// These were never written over, and stay so.
    [Fact]
    public void A_budget_and_a_day_that_are_being_typed_stay_too() => OnWindowThread(async () =>
    {
        var model = await Demo();
        var window = await OpenSmall(model);
        window.Go(Place.Usage);
        await Settle(window);
        var (page, usage) = ((TokensPage)window.Page, (TokensModel)((TokensPage)window.Page).DataContext);
        await Until(() => usage.CanFilter, "counted");
        usage.Period = Period.Own;
        await Settle(window);
        page.BudgetBox.Text = "12";
        page.FirstDay.ApplyTemplate();
        var day = (DatePickerTextBox)page.FirstDay.Template.FindName("PART_TextBox", page.FirstDay);
        day.Text = "1/2";
        await model.LoadAsync();
        await usage.CountAsync(again: true);
        await Settle(window);
        Assert.Equal(("12", "1/2"), (page.BudgetBox.Text, day.Text));
        window.Close();
    });
}
