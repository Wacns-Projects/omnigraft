using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;
using OmniGraft.App;
using OmniGraft.Core;
using OmniGraft.Tests;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>The language of the windows, and the texts that are still missing in one. docs/languages.md tells how the next area is added.</summary>
[Collection("Look")]
public sealed class LanguagesTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    private readonly (CultureInfo Now, CultureInfo? Later) before = (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture);
    private readonly IReadOnlyList<string> ready = Languages.Ready;

    public void Dispose()
    {
        Languages.Use(null);
        Languages.Ready = ready;
        (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture) = before;
    }

    /// What is done, in tests/OmniGraft.AppTests/Areas, one file for each area. A line is the name of a source file without its ending. "category: Look" is a part of the page of settings,
    /// and "no: Glyph" a name inside the program, which nobody sees, with \n for the next line. Lines that begin with # are notes.
    private static readonly string[] Lines = [.. Directory.GetFiles(Path.Combine(TextsInCode.Source(), "..", "tests", "OmniGraft.AppTests", "Areas"), "*.txt").SelectMany(File.ReadAllLines).Where(l => l.Length > 0 && l[0] != '#')];
    private static IEnumerable<string> Marked(string mark) => Lines.Where(l => l.StartsWith(mark)).Select(l => l[mark.Length..]);
    private static readonly HashSet<string> Areas = [.. Lines.Where(l => !l.StartsWith("no: ") && !l.StartsWith("category: "))], CategoriesDone = [.. Marked("category: ")], NoTexts = [.. Marked("no: "), .. Marked("no: ").Select(l => l.Replace("\\n", "\n"))];

    private static (List<TextsInCode.Text> Known, List<TextsInCode.Text> Loose) Texts()
    {
        var (known, loose) = (new List<TextsInCode.Text>(), new List<TextsInCode.Text>());
        var done = Areas;
        foreach (var file in Directory.GetFiles(TextsInCode.Source(), "*", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]")))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".xaml") && done.Contains(name[..^5]))
                TextsInCode.ReadXaml(XDocument.Load(file).Root!, name, known, loose, p => p.Name.LocalName == "SettingCategory" && !CategoriesDone.Contains(p.Attributes().FirstOrDefault(a => a.Name.LocalName == "Name")?.Value ?? ""));
            if (!name.EndsWith(".cs") || name == "Phrases.cs") continue;
            var others = new List<TextsInCode.Text>();
            TextsInCode.Read(File.ReadAllText(file).ReplaceLineEndings("\n"), name, known, others);
            // The command stays English, and has files with the same names, such as Program.cs.
            if (done.Contains(name.Replace(".xaml.cs", "").Replace(".cs", "")) && !file.Contains("OmniGraft.Cli")) loose.AddRange(others);
            // Wrong in every file, but for the one that translates what stands in XAML.
            else if (name != "Languages.cs") loose.AddRange(others.Where(t => t.Kind == TextsInCode.Misused));
        }
        return (known, loose);
    }

    /// All of them at once, as each is one more text to write.
    private static void None(IEnumerable<string> wrong) => Assert.True(!wrong.Any(), string.Join("\n", wrong.Distinct()));

    [Fact]
    public void The_areas_that_are_done_have_no_text_that_nobody_can_translate() =>
        None(Texts().Loose.Where(t => !NoTexts.Contains(t.Its.ReplaceLineEndings("\n")) && !NoTexts.Contains(t.Its)).Select(t => $"{t.File}: {t.Its}"));

    /// What the template has: all that goes through Phrase or Dress, and what Phrase itself puts between the things of a list.
    internal static List<TextsInCode.Text> Translatable() => [new("Phrases.cs", ", "), .. Texts().Known];

    [Fact]
    public void No_language_file_has_anything_wrong_in_it()
    {
        var known = Translatable().Select(t => PhraseBook.Plain(t.Its)).ToHashSet();
        // So that a reader of code that finds nothing doesn't pass.
        Assert.True(known.Count > 350, $"{known.Count}");
        Assert.Contains("ar", Languages.Files);
        foreach (var code in Languages.Files)
        {
            // Windows writes pt-BR, and it is compared with that.
            Assert.DoesNotContain('_', code);
            var (wrong, said) = Look(Languages.Read(code), known);
            foreach (var text in said) output.WriteLine(text);
            None(wrong);
        }
    }

    /// Whoever changes an English text needn't know the other languages. What is missing there is English until it is translated in Crowdin, and what is too many goes with the next file from there. Both only stand in what the test says.
    private static (IReadOnlyList<string> Wrong, IReadOnlyList<string> Said) Look(PhraseBook book, IReadOnlyCollection<string> known)
    {
        var code = book.Code;
        var wrong = book.Problems.Select(p => $"{code}: {p}").ToList();
        var has = known.Count(book.Texts.Contains);
        // A file that leaves out what isn't translated would look as if it were done.
        if (Languages.IsDone(book) && has < known.Count * (Languages.Enough - 0.05)) wrong.Add($"{code} would be offered with {has} of {known.Count} texts. A file needs every text of the template, with nothing behind msgstr where it isn't translated");
        return (wrong, [.. book.Texts.Except(known).Select(t => $"{code} has a text that isn't in OmniGraft any more: {t}"), $"{code} has {has} of {known.Count} texts"]);
    }

    [Fact]
    public void A_language_is_offered_by_itself_once_nearly_all_of_it_is_translated()
    {
        static PhraseBook Book(int done, int open) => PhraseBook.Read(Po.Of("de", [.. Enumerable.Range(0, done + open).Select(n => ($"Text {n}", (object)(n < done ? $"Wort {n}" : "")))]));
        Assert.Equal((true, true, false, false), (Languages.IsDone(Book(10, 0)), Languages.IsDone(Book(9, 1)), Languages.IsDone(Book(8, 2)), Languages.IsDone(Book(0, 0))));
        var known = Enumerable.Range(0, 10).Select(n => $"Text {n}").ToList();
        Assert.Empty(Look(Book(9, 1), known).Wrong);
        Assert.Empty(Look(Book(3, 7), known).Wrong);
        // Only those that are translated stand in it.
        Assert.StartsWith("de would be offered with 3 of 10 texts", Assert.Single(Look(Book(3, 0), known).Wrong));
        Assert.Equal(["de has a text that isn't in OmniGraft any more: Text 9", "de has 9 of 9 texts"], Look(Book(10, 0), [.. known.Take(9)]).Said);
        // Each file that is there now is offered or not by this alone.
        Assert.Equal(Languages.Files.Where(c => Languages.IsDone(Languages.Read(c))), Languages.Ready);
    }

    [Fact]
    public void No_text_is_kept_from_before_the_language_was_known_or_lost_to_a_constant()
    {
        var files = Directory.GetFiles(TextsInCode.Source(), "*.cs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]")).ToDictionary(f => Path.GetFileName(f) + Path.GetDirectoryName(f), File.ReadAllText);
        // Made once when the program starts, or with the first use of its class.
        var once = new Regex(@"static (?:readonly )?[\w<>\[\]\?, .]+ \w+(?: \{ get; \})? = [^;]*?\bPhrase\.(?:Of|Count|Comma)\b[^;]*;");
        Assert.Matches(once, "public static IReadOnlyList<Choice<int>> All { get; } = [new(1, Phrase.Of(\"One\"))];");
        None(files.SelectMany(f => once.Matches(f.Value).Select(m => m.Value)));
        // C# makes one plain text of a sentence whose parts are all constant, and no language file has that.
        var constant = files.Values.SelectMany(f => Regex.Matches(f, @"const string ([^;]+);")).SelectMany(m => Regex.Matches(m.Groups[1].Value, @"(?:^|, )(\w+) = ")).Select(m => m.Groups[1].Value).ToHashSet();
        bool IsConstant(TextsInCode.Text text, string hole) => Regex.Match(hole, @"^(?:(\w+)\.)?(\w+)$") is { Success: true } its && constant.Contains(its.Groups[2].Value)
            && files.Any(f => f.Key.StartsWith(its.Groups[1].Length > 0 ? its.Groups[1].Value + ".cs" : text.File) && Regex.IsMatch(f.Value, $@"const string [^;]*\b{its.Groups[2].Value} = "));
        None(Texts().Known.Where(t => t.Holes is { Count: > 0 } holes && holes.All(h => IsConstant(t, h))).Select(t => $"{t.File}: {t.Its}"));
    }

    [Theory]
    [InlineData("Say(\"Two words\" + \"Word\" + \"code\");", "", "Two words|Word")]
    [InlineData("Say(Phrase.Of(\"Two words\")); // \"In a comment\"", "Two words", "")]
    [InlineData("Phrase.Of($\"Move {Name(\"an app\", '\"')} up\")", "Move {0} up", "an app")]
    [InlineData("Phrase.Of($\"See {(a ? Phrase.Of(\"one thing\") : b)}\")", "See {0}|one thing", "")]
    [InlineData("Phrase.Count(n, $\"1 day\", $\"{Numbers.Count(n):count} days\") + Phrase.Of(\"Open\", \"a state\") + Phrase.Of(a ? \"This one\" : \"That one\")", "{count} days|Open [a state]|This one|That one", "")]
    [InlineData("Phrase.Count(n, $\"1 day\", $\"{n:count} days\", \"left\") + Phrase.Of(a?.B(\"x y\") ?? c ? \"This one\" : d == 1 ? \"That one\" : \"No one\", \"a state\")", "{count} days [left]|This one [a state]|That one [a state]|No one [a state]", "")]
    [InlineData("Phrase.Count(n, $\"{a} is open\", $\"{a} are open\")", "{0} are open", "")]
    // What Phrase is really asked for is another text each time, and no file can have it.
    [InlineData("Phrase.Of(\"Two words \" + name)", "", "Phrase.Of(\"Two words \" + name)")]
    [InlineData("Phrase.Of(\"Two words \" + \"and more\")", "", "Phrase.Of(\"Two words \" + \"and more\")")]
    [InlineData("Phrase.Of(a ? $\"Move {b} up\" : \"Move up\")", "", "Phrase.Of(a ? $\"Move {b} up\" : \"Move up\")")]
    [InlineData("Phrase.Of(a ? Name(\"Two words\") : \"Move up\")", "", "Phrase.Of(a ? Name(\"Two words\") : \"Move up\")")]
    [InlineData("Phrase.Of(title)", "", "Phrase.Of(title)")]
    [InlineData("Phrase.Of(\"Open\", about)", "", "Phrase.Of(\"Open\", about)")]
    [InlineData("Phrase.Count(n, $\"1 day\", a ? $\"{n:count} days\" : $\"{n:count} nights\")", "", "Phrase.Count(n, $\"1 day\", a ? $\"{n:count} days\" : $\"{n:count} nights\")")]
    // The file couldn't leave the number out, as it doesn't know which part it is.
    [InlineData("Phrase.Count(n, $\"1 day\", $\"{n} days\")", "", "Phrase.Count(n, $\"1 day\", $\"{n} days\")")]
    [InlineData("Phrase.Count(n, $\"1 day\", $\"{Numbers.Count(n)} days\")", "", "Phrase.Count(n, $\"1 day\", $\"{Numbers.Count(n)} days\")")]
    [InlineData("Phrase.Of($\"{n:count} days\")", "", "Phrase.Of($\"{n:count} days\")")]
    public void The_reader_of_code_knows_what_goes_through_Phrase(string code, string known, string loose)
    {
        var (its, others) = (new List<TextsInCode.Text>(), new List<TextsInCode.Text>());
        TextsInCode.Read(code, "", its, others);
        Assert.Equal((known, loose), (string.Join("|", its.Select(t => t.Its)), string.Join("|", others.Select(t => t.Its))));
    }

    [Theory]
    [InlineData("<Button Content='Restore' local:Languages.About='a button' ToolTip='Two words' />", "Restore [a button]|Two words [a button]", "")]
    [InlineData("<DataTemplate><Button Content=\"{local:Said Restore, 'a button'}\" ToolTip='{local:Said Now}' /></DataTemplate>", "Restore [a button]|Now", "")]
    [InlineData("<Button><Button.ContextMenu><ContextMenu><MenuItem Header='_Two words' /></ContextMenu></Button.ContextMenu></Button>", "_Two words", "")]
    // Nothing translates what a control of our own takes in a property that nobody told Dress of.
    [InlineData("<local:Box Caption='Two words' Mode='Fast' Kind='Word' />", "", "Two words|Fast|Word")]
    [InlineData("<Button Style='{StaticResource Quiet}' HorizontalAlignment='Left' Click='Save' Tag='Two words' Margin='0,2,8,2' />", "", "Two words")]
    // A list of parts that is kept beside the page is made without it.
    [InlineData("<Page><Page.Resources><TextBlock Text='Two words' /></Page.Resources></Page>", "", "Two words")]
    public void The_reader_of_XAML_knows_what_Dress_finds(string xaml, string known, string loose)
    {
        var (its, others) = (new List<TextsInCode.Text>(), new List<TextsInCode.Text>());
        TextsInCode.ReadXaml(XElement.Parse($"<X xmlns:local='app'>{xaml}</X>"), "", its, others, _ => false);
        Assert.Equal((known, loose), (string.Join("|", its.Select(t => t.Its)), string.Join("|", others.Select(t => t.Its))));
    }

    [Fact]
    public void One_English_text_in_XAML_can_have_two_meanings_and_menus_and_tips_are_translated_once() => TokensWindowTests.OnWindowThread(() =>
    {
        Phrase.Book = PhraseBook.Read(Po.Of("de", ("Show", "Zeigen"), ("Show [what is listed]", "Anzeige"), ("Zeigen", "falsch"), ("Link", "Verweis")));
        var (label, button) = (new TextBlock { Text = "Show" }, new Button { Content = "Show", ToolTip = new ToolTip { Content = "Link" }, ContextMenu = new() { Items = { new MenuItem { Header = "Show" } } } });
        Languages.SetAbout(label, "what is listed");
        var page = new StackPanel { Children = { label, button, new Button { ContextMenu = button.ContextMenu, ToolTip = button.ToolTip } } };
        Languages.Dress(page);
        Assert.Equal(("Anzeige", "Zeigen"), (label.Text, button.Content));
        var category = new SettingCategory { Title = "Show" };
        Languages.SetAbout(category, "what is listed");
        Languages.Dress(category);
        Assert.Equal("Anzeige", category.Title);
        Assert.Equal(("Zeigen", "Verweis"), (((MenuItem)button.ContextMenu.Items[0]!).Header, ((ToolTip)button.ToolTip).Content));
        Assert.Equal(("Zeigen", "Anzeige"), (new SaidExtension("Show").ProvideValue(null!), new SaidExtension("Show", "what is listed").ProvideValue(null!)));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_letter_that_goes_with_Alt_is_that_of_the_language_on_a_button_with_a_picture_too() => TokensWindowTests.OnWindowThread(() =>
    {
        Phrase.Book = PhraseBook.Read(Po.Of("de", ("_Open", "Ö_ffnen")));
        var words = new AccessText { Text = "_Open" };
        Assert.Equal('O', words.AccessKey);
        Languages.Dress(new StackPanel { Children = { new Button { Content = new StackPanel { Children = { words } } } } });
        Assert.Equal(("Ö_ffnen", 'f'), (words.Text, words.AccessKey));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_menu_behind_a_button_of_a_page_is_translated() => TokensWindowTests.OnWindowThread(() =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var backend = new DemoBackend();
        var all = backend.Accounts().ToList();
        var page = new TokensPage(new TokensModel(backend, () => all, () => DateTimeOffset.Now, default));
        // The page isn't translated yet and does this itself later.
        Languages.Dress(page);
        var items = ((Button)page.FindName("MoreButton")).ContextMenu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(9, items.Count);
        Assert.All(items, i => Assert.True($"{i.Header}".StartsWith('[') && $"{i.ToolTip}".StartsWith('['), $"{i.Header}: {i.ToolTip}"));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_control_of_our_own_takes_its_texts_from_the_page_in_the_language() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var (_, window, page) = await Settings();
        var (show, usage) = ((SettingLine)page.OpenKeyBox.FindName("Line"), (SettingLine)page.UsageKeyBox.FindName("Line"));
        Assert.Equal(("Shortcut key to show OmniGraft", "Shortcut key for usage"), (show.English, usage.English));
        foreach (var text in new[] { show.Text, page.OpenKeyBox.OffName, usage.Text }) Assert.StartsWith("[", text);
        // Both the words of the language and the English ones find it.
        Assert.Contains("[hótkéý kéýbóárd", show.Words);
        Assert.Contains("hotkey keyboard combination global", show.Words);
        Assert.DoesNotContain("for usage", show.Words);
        window.Close();
    });

    [Fact]
    public void What_is_known_of_a_limit_is_said_in_whole_sentences_of_the_language()
    {
        var now = new DateTimeOffset(2026, 7, 21, 12, 0, 0, TimeSpan.Zero);
        var texts = Po.Of("de", ("in {0} h {1} min", "noch {0} Std. {1} Min."), ("in {0} d {1} h", "noch {0} T. {1} Std."), ("in {0} min", "noch {0} Min."), ("in under a minute", "gleich"), ("Resets in {0} h {1} min", "Neu in {0} Std. {1} Min."));
        Assert.Equal("in 3 h 5 min", Wording.In(now.AddMinutes(185), now));
        Phrase.Book = PhraseBook.Read(texts);
        Assert.Equal(("noch 3 Std. 5 Min.", "noch 2 T. 1 Std.", "noch 7 Min.", "gleich"), (Wording.In(now.AddMinutes(185), now), Wording.In(now.AddHours(49), now), Wording.In(now.AddMinutes(7), now), Wording.In(now.AddSeconds(7), now)));
        Assert.Equal("Neu in 3 Std. 5 Min.", Wording.ResetsIn(now.AddMinutes(185), now));
        Phrase.Book = null;
        // As a part of a sentence, English has the same words with a small letter.
        foreach (var left in new[] { 0, 0.4, 72 }) Assert.Equal((Wording.Left(left).ToLowerInvariant(), Wording.Used(left).ToLowerInvariant()), (Wording.Within(left, false), Wording.Within(left, true)));
    }

    [Fact]
    public void The_names_of_limits_and_of_the_usual_account_are_in_the_language_everywhere() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var english = new Regex("weekly|-hour|usage|other|default|credits", RegexOptions.IgnoreCase);
        void Said(IEnumerable<string> texts) { var all = texts.ToList(); Assert.NotEmpty(all); None(all.Where(t => english.IsMatch(t))); }
        Said([Wording.LimitName("Code review usage"), Wording.LimitWithin("Code review usage"), Wording.LimitName("Other weekly"), Wording.LimitWithin("Other"), .. Wording.Spending(new(Unlimited: true))]);
        Said([HiddenNames.Name(Provider.Claude, "Default", Figures.KeyOf(Account.Default(Provider.Claude))), HiddenNames.Name(Provider.Claude, Account.DefaultName, null)]);
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await Task.WhenAll(model.PollAsync(), model.RefreshAsync());
        Said(model.Rows.SelectMany(r => r.Limits).Select(l => l.Name));
        Said(model.Groups.Select(g => Listing.Together(g.Rows, model.Settings)).Where(t => t.Length > 0));
        Said([model.Best!.Name, model.RunsOutFirst!.Figure]);
        Said(MiniLimits.Choices(model).SelectMany(c => new[] { c.Account, c.Name }));
        model.TrayLimit = "Opus weekly";
        Said(model.TrayLimitChoices.Select(c => c.Value));
        // A limit of one model that stopped a session.
        var fake = new FakeBackend { EveryoneSignedIn = true };
        fake.Limits["work"] = [new("5-hour", 80, AppTests.Now.AddHours(6)), new("Opus weekly", 0, AppTests.Now.AddHours(5)) { Extra = true, Covers = "Opus" }];
        var main = new MainModel(fake, () => AppTests.Now);
        await main.LoadAsync();
        await main.RefreshAsync();
        Said([main.RoomOf(StoppedModelTests.One(1, kind: StopKind.AtLimit, home: main.Rows.First(r => r.Account.Provider == Provider.Claude && r.RealName == "work").Account) with { At = AppTests.Now.AddMinutes(-20) })]);
    });

    [Fact]
    public void The_limits_of_the_page_of_usage_are_in_the_language_and_still_found_by_it() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var (now, usual, asOf) = (new DateTimeOffset(2030, 5, 14, 12, 0, 0, TimeSpan.Zero), Account.Default(Provider.ChatGpt), "");
        var backend = new FakeBackend();
        backend.Tokens[usual.Name] = [new TokenUse(now.AddHours(-1), "gpt-6-sol", @"C:\work\shop", "1", 0, 0, 0, 0, 5_000)];
        var model = new TokensModel(backend, () => [usual], () => now, default, () => [new(usual, "Weekly", now.AddDays(-2), now.AddDays(5)) { AsOf = asOf }]) { Story = (_, _) => Task.FromResult<LimitCase?>(null) };
        await model.CountAsync();
        await model.Showing;
        var line = Assert.Single(model.SinceReset);
        None(new[] { line.Name, line.Limit }.Concat(model.LookChoices.Select(c => c.Value)).Where(t => t.Contains("Weekly")));
        Assert.Equal(2, model.LookChoices.Count);
        // A new reading finds its line, and the choice stays.
        asOf = "read again";
        await model.LookAgainAsync();
        Assert.Equal(("read again", 2), (Assert.Single(model.SinceReset).AsOf, model.LookChoices.Count));
        // The boxes of a price say one sentence each.
        var spoken = new PriceLine("gpt-6-sol", model, () => { }).Boxes.Select(b => b.Spoken).ToList();
        Assert.Equal(5, spoken.Distinct().Count());
        Assert.All(spoken, OneText);
    });

    [Fact]
    public void A_key_is_shown_in_the_language_and_saved_as_before() => TokensWindowTests.OnWindowThread(() =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var settings = new Settings();
        var keys = new AppKeys(settings, () => { });
        var key = KeyCombination.Read("Ctrl+Shift+J")!;
        Assert.Null(keys.Choose(KeyAction.Refresh, key));
        Assert.Equal(("Ctrl+Shift+J", key.Shown), (settings.Keys[nameof(KeyAction.Refresh)], keys.Text(KeyAction.Refresh)));
        Assert.NotEqual("Ctrl+Shift+J", key.Shown);
        // One key for two things is still found, although neither is compared by what is shown.
        var model = new MainModel(new DemoBackend());
        model.UsageKey.Start(_ => null);
        model.UsageKey.Choose(KeyCombination.Read("Ctrl+Shift+U")!);
        Assert.Contains(KeyCombination.InWords("Ctrl+Shift+U"), model.UsageKey.Text);
        model.OpenKey.Start(_ => null);
        model.OpenKey.Choose(KeyCombination.Read("Ctrl+Shift+U")!);
        Assert.Equal((true, false), (model.UsageKey.IsOn, model.OpenKey.IsOn));
        return Task.CompletedTask;
    });

    [Fact]
    public void News_that_is_translated_is_shown_and_the_rest_in_English()
    {
        var english = News.Parse("## 3.0.0\n\n- New\n\n## 2.0.0\n\n- One\n- Two\n\n## 1.0.0\n\n- Old");
        // The version 3.0.0 isn't there yet, and in 2.0.0 a line is missing.
        var shown = News.In(News.Parse("## 2.0.0\n\n- Eins\n\n## 1.0.0\n\n- Alt"), english);
        Assert.Equal(["3.0.0: New", "2.0.0: One, Two", "1.0.0: Alt"], shown.Select(v => $"{v.Version}: {string.Join(", ", v.Lines.Select(l => l.Texts[0].Text))}"));
        // Without a file for the language, all of it is English.
        Languages.Use(MadeUpLanguages.Right);
        Assert.Equal(MainModel.VersionNumber, News.All()[0].Version);
    }

    [Fact]
    public void A_sign_in_a_sentence_is_no_letter_for_Alt()
    {
        Assert.Equal(("Refresh usage", "HTTP_PROXY is set."), (PhraseBook.Plain("Refr_esh usage"), PhraseBook.Plain("HTTP_PROXY is set.")));
        Assert.Equal("Tell me when it is reached.", PhraseBook.Plain("_Tell me when it is reached."));
        Languages.Use(PhraseBook.Read(Po.Of("de", ("HTTP_PROXY is set.", "HTTP_PROXY ist gesetzt."))));
        Assert.Equal("HTTP_PROXY ist gesetzt.", Phrase.Of("HTTP_PROXY is set."));
        // The letter for Alt can be anywhere in the translation. What a screen reader says of it has none.
        Languages.Use(PhraseBook.Read(Po.Of("de", ("Tell me when it is reached.", "Sag mir _Bescheid, wenn es erreicht ist."))));
        Assert.Equal(("Sag mir _Bescheid, wenn es erreicht ist.", "Sag mir Bescheid, wenn es erreicht ist."), (Phrase.Of("_Tell me when it is reached."), Phrase.Of("Tell me when it is reached.")));
    }

    /// Not put together from texts, each of which would have brackets of its own.
    private static void OneText(string text) => Assert.True(text.Count(c => c == '[') == 1 && text[0] == '[', text);

    [Fact]
    public void A_removed_folder_and_a_token_of_Vault_have_sentences_of_their_own()
    {
        var left = new LeftLine(new(@"C:\made up\trial_1", Provider.Claude, "trial_1", new(new Dictionary<SpaceKind, long>(), new Dictionary<CacheKind, long>(), 0, 0, null), false));
        var vault = new SecretGroup(new(new("vault"), "hvs.••••••", "", null!, "", StepKind.Prompt, default!, default, 1));
        Assert.Equal(("Folder “trial__1” of a removed Claude account", "Open the folder “trial_1” of a removed Claude account", "Delete the folder “trial_1” of a removed Claude account"), (left.Name, left.OpenSpoken, left.DeleteSpoken));
        Assert.StartsWith("First get a new one from whoever runs that Vault, and put it where the old one was used. Then ", vault.Advice);
        Languages.Use(MadeUpLanguages.Long);
        Assert.All(new[] { left.Name, left.OpenSpoken, left.DeleteSpoken }, OneText);
        // Two whole sentences, one after the other.
        Assert.Equal(2, vault.Advice.Count(c => c == '['));
    }

    [Fact]
    public void No_text_is_cut_or_looked_for_by_its_English_words()
    {
        var wrong = new Regex("""\.(?:StartsWith|EndsWith|Contains|IndexOf|Replace|Split|TrimStart|TrimEnd)\("(?:[A-Z][a-z]+[^"]*|[a-z]+ [^"]*| [a-z]+ ?)"|\["[^"]+"\.Length|[!=]= "[A-Z][a-z]+[^"]*["]|"[A-Z]" \+ \w+\[\d|Wording\.(?:Left|Used)\(.*\)\.ToLower|Levels\.Text\(.*\)\.ToLower|char\.ToLowerInvariant\(\w+\[0\]\) ?\+|\{char\.ToLowerInvariant\(\w+\[0\]\)\}""");
        foreach (var its in new[] { "said.StartsWith(\"Ready\"", "text[\"Resets \".Length..]", "if (a == \"Saved.\")", "\"A\" + old[2..]", "Wording.Left(l.Remaining).ToLowerInvariant()", "{char.ToLowerInvariant(used[0])}{used[1..]}" }) Assert.Matches(wrong, its);
        // Names inside the program, and what others wrote: names of tools, files and plans.
        string[] fine = ["Name == \"", "(of == \"", "Names == \"", "Tool == \"Bash\"", "Tool != \"Bash\"", "version != \"Version\"", "StartsWith(\"Copyright\"", "[\"https://\".Length", "name == \"OmniGraft\"", "Plan == \"Free\"", "\"Weekly\"", "bytes."];
        var found = Directory.GetFiles(Path.Combine(TextsInCode.Source(), "OmniGraft.App"), "*.cs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]"))
            .SelectMany(f => File.ReadAllLines(f).Where(l => wrong.Matches(l).Any(m => !fine.Any(x => l[Math.Max(0, m.Index - 12)..(m.Index + m.Length)].Contains(x)))).Select(l => $"{Path.GetFileName(f)}: {l.Trim()}")).ToList();
        None(found);
    }

    [Fact]
    public void A_text_that_stands_for_two_kinds_of_things_has_been_decided_on()
    {
        // “Restore” over a card and on a button are two words in many languages. Those here are the same thing in both places.
        string[] same = ["Agents", "Compare models", "Keyboard shortcuts", "Models", "Projects", "Saved commands", "Usage"];
        static List<IGrouping<string, TextsInCode.Text>> InTwo(IEnumerable<TextsInCode.Text> known) => known.Where(t => t.Kind.Length > 0 && !t.Its.EndsWith(']')).GroupBy(t => t.Its.Replace("_", "")).Where(g => g.Select(t => t.Kind).Distinct().Count() > 1 && g.Key.Count(c => c == ' ') < 2).ToList();
        var its = new List<TextsInCode.Text>();
        TextsInCode.ReadXaml(XElement.Parse("<X><SettingCard Heading='Restore' /><Button Content='_Restore' /><TextBlock Text='Show' /><Button Content='Show' xmlns:l='app' l:Languages.About='a button' /></X>"), "", its, [], _ => false);
        Assert.Equal("Restore", Assert.Single(InTwo(its)).Key);
        var both = InTwo(Texts().Known);
        None(both.Where(g => !same.Contains(g.Key)).Select(g => $"{g.Key}: {string.Join(", ", g.Select(t => $"{t.Kind} in {t.File}").Distinct())}"));
        None(same.Where(s => both.All(g => g.Key != s)));
    }

    [Fact]
    public void A_message_is_copied_without_the_hidden_marks() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Right);
        TokensWindowTests.messagesCopied = [];
        var command = "omnigraft list";
        var text = new TextBlock { Text = Phrase.Of($"Run {command}") };
        Messages.SetIsMessage(text, true);
        var window = new Window { Content = text, Left = -20_000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        await Idle(window);
        Assert.Contains('\u200E', text.Text);
        Assert.True(Messages.CopyNext(window));
        Assert.EndsWith(" omnigraft list", Assert.Single(TokensWindowTests.messagesCopied));
        Assert.DoesNotContain('\u200E', TokensWindowTests.messagesCopied[0]);
        window.Close();
    });

    [Fact]
    public void Nothing_is_offered_or_used_until_a_language_is_ready() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Ready = [];
        Languages.Start("", new("ar-SA"));
        Languages.Start("ar", new("ar-SA"));
        Assert.Null(Phrase.Book);
        var (model, window, page) = await Settings();
        Assert.Equal((Visibility.Collapsed, ""), (page.LanguageCard.Visibility, model.Language));
        Assert.DoesNotContain(page.Find("language"), f => f.Setting.Key == "Language of OmniGraft");
        window.Close();
        Languages.Ready = ["ar"];
        (model, window, page) = await Settings();
        Assert.Equal(["Same as Windows", "English", "العربية"], page.LanguageChoice.Items.Cast<Choice<string>>().Select(c => c.Value));
        Assert.Contains(page.Find("arabic"), f => f.Setting.Key == "Language of OmniGraft");
        var note = model.LanguageNote;
        page.LanguageChoice.SelectedIndex = 2;
        Assert.Equal(("ar", "ar"), (model.Language, model.Settings.Language));
        Assert.Contains("open it again", model.LanguageNote);
        // It holds from the next start only, so back is as before.
        page.LanguageChoice.SelectedIndex = 0;
        Assert.Equal((null, note, ""), (Phrase.Book, model.LanguageNote, model.Settings.Language));
        window.Close();
    });

    [Fact]
    public void The_language_is_the_chosen_one_or_that_of_Windows_or_English()
    {
        Languages.Ready = ["ar", "pt-BR"];
        string? Code(string chosen, string windows) => Languages.CodeFor(chosen, new(windows));
        Assert.Equal(("ar", "ar", "pt-BR"), (Code("", "ar-EG"), Code("ar", "de-DE"), Code("", "pt-BR")));
        // One of a later version, English by choice, and one that isn't there.
        Assert.Equal((null, null, null, null), (Code("tlh", "ar-EG"), Code("en", "ar-EG"), Code("", "de-DE"), Code("", "pt-PT")));
        Languages.Start("", new("ar-EG"));
        Assert.Equal("ar", Phrase.Book?.Code);
    }

    [Fact]
    public void Days_are_in_the_language_and_the_clock_and_the_numbers_as_in_Windows()
    {
        var german = new CultureInfo("de-DE");
        var mixed = Languages.Mixed("ar", german);
        var day = new DateTime(2026, 7, 21, 14, 30, 0);
        Assert.Equal(("1.234,5", "14:30", "21.07.2026", DayOfWeek.Monday), (1234.5.ToString("N1", mixed), day.ToString("t", mixed), day.ToString("d", mixed), mixed.DateTimeFormat.FirstDayOfWeek));
        Assert.Equal(new CultureInfo("ar").DateTimeFormat.GetDayName(DayOfWeek.Tuesday), day.ToString("dddd", mixed));
        // The person's own Arabic, and a language that Windows doesn't know, stay as Windows has them.
        Assert.Same(german, Languages.Mixed("de", german));
        Assert.Same(german, Languages.Mixed("xx-nowhere", german));
    }

    [Fact]
    public void The_menu_and_Settings_Look_have_no_English_left() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, Width = 1200, Height = 900, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        window.Show();
        await Idle(window);
        var menu = English(window.Menu).ToList();
        foreach (var place in window.PlacesNow) menu.AddRange(English(window.MenuFor(place)));
        None(menu);
        var page = (SettingsPage)window.GoTo(Place.Settings);
        page.Choose(page.Look);
        await Idle(window);
        None(English(page.Look).ToList());
        Assert.All(page.CategoryList.Items.Cast<CategoryLine>(), c => Assert.StartsWith("[", c.Title));
        window.Close();
    }, minutes: 2);

    [Fact]
    public void Several_PCs_has_no_English_left() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var (model, window, page) = await Settings();
        page.Choose(page.BackupAndReset);
        await Idle(window);
        var box = page.BackupPart.SyncPart;
        None(English(box).ToList());
        var dialog = new SyncDialog(model.Sync) { Left = -20_000, WindowStartupLocation = WindowStartupLocation.Manual };
        dialog.Show();
        dialog.Take(DemoBackend.DemoSync.Folder);
        await dialog.Read;
        await Idle(dialog);
        // The names of settings and their values belong to another area.
        string[] names = [dialog.FolderText.Text, dialog.FewerNote.Text, dialog.SentNote.Text, .. dialog.ChangesList.Items.Cast<SettingChange>().SelectMany(c => new[] { c.Name, c.Text })];
        None(English(dialog).Where(t => !names.Any(n => t.EndsWith(": " + n))).ToList());
        Assert.StartsWith("[", dialog.FewerNote.Text);
        dialog.Close();
        await model.Sync.TurnOnAsync(DemoBackend.DemoSync.Folder, ["look", "limits"]);
        await Idle(window);
        Assert.All(new[] { model.Sync.State, model.Sync.BackNote, model.Sync.Note, $"{box.SetUpButton.Content}" }, t => Assert.StartsWith("[", t));
        var back = new SyncBackDialog(model.Sync.Back());
        Assert.StartsWith("[", back.Title);
        back.Close();
        window.Close();
    });

    /// What the made-up language puts accents on, and stands there without: it doesn't come from Phrase.
    private static IEnumerable<string> English(DependencyObject root)
    {
        // Names, which are the same in every language, and what the examples of the demo are called.
        var names = new[] { "OmniGraft", "Claude", "ChatGPT", "Antigravity", "Kimi", "Grok", "Codex", "Ctrl", "Shift", "Alt", "Plus", "Minus", "Max", "Pro", "work", "home", "private", "USD", "Space", "Segoe" };
        bool IsEnglish(string text) => Regex.Matches(text, "[A-Za-z]{3,}").Select(m => m.Value).Any(w => Regex.IsMatch(w, "[aeiouyAEIOUY]") && !names.Contains(w, StringComparer.OrdinalIgnoreCase));
        foreach (var part in Within(root).OfType<FrameworkElement>())
        {
            if (part is TextBlock { IsVisible: true } text && !text.FontFamily.Source.Contains("Icons") && IsEnglish(text.Text)) yield return $"{part.GetType().Name}: {text.Text}";
            foreach (var (what, its) in new[] { ("name", AutomationProperties.GetName(part)), ("help", AutomationProperties.GetHelpText(part)), ("tip", part.ToolTip as string ?? (part.ToolTip as ToolTip)?.Content as string ?? "") })
                if (IsEnglish(its)) yield return $"{what} of {part.GetType().Name} {part.Name}: {its}";
        }
    }
    private static IEnumerable<DependencyObject> Within(DependencyObject root) =>
        root is ContextMenu menu ? menu.Items.OfType<MenuItem>().SelectMany(i => new DependencyObject[] { i }.Concat(i.Header is string s ? [new TextBlock { Text = s }] : [])) : TokensWindowTests.Inside<DependencyObject>(root).Prepend(root);

    [Fact]
    public void Settings_are_found_by_the_words_of_the_language_and_by_the_English_ones() => TokensWindowTests.OnWindowThread(async () =>
    {
        // Not the file itself, which Crowdin writes and which has only what somebody approved.
        Languages.Use(PhraseBook.Read(Po.Of("ar", ("Settings", "الإعدادات"), ("Zoom", "التكبير"))));
        var (_, window, page) = await Settings();
        Assert.Equal((FlowDirection.RightToLeft, "الإعدادات"), (window.FlowDirection, page.Title));
        foreach (var word in new[] { "التكبير", "zoom", "magnifier" }) Assert.Contains(page.Find(word), f => f.Setting.Key == "Zoom" && f.Setting.Name == "التكبير");
        // The code finds a setting by its English name.
        page.OpenInfo("Zoom");
        window.Close();
    });

    [Fact]
    public void Right_to_left_turns_the_window_but_neither_codes_nor_time() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Right);
        var (_, window, page) = await Settings();
        page.Choose(page.Look);
        await Idle(window);
        Assert.Equal(FlowDirection.RightToLeft, page.Look.FlowDirection);
        var turned = TokensWindowTests.Inside<FrameworkElement>(page).ToList();
        foreach (var name in new[] { "PageBox", "AccentBox", "KeyBox", "Columns" }) Assert.Equal(FlowDirection.LeftToRight, turned.First(p => p.Name == name).FlowDirection);
        Assert.Equal((FlowDirection.LeftToRight, FlowDirection.LeftToRight, FlowDirection.LeftToRight), (new LimitChart().FlowDirection, new ActivityGrid().FlowDirection, new Ring().FlowDirection));
        // Its times are drawn, and would be mirrored.
        var track = new ResetTrack();
        _ = new StackPanel { FlowDirection = FlowDirection.RightToLeft, Children = { track } };
        Assert.Equal(FlowDirection.LeftToRight, track.FlowDirection);
        window.Close();
    });

    [Fact]
    public void What_is_put_back_after_an_update_is_not_known_by_its_words() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var (_, window, page) = await Settings();
        page.Choose(page.AccountsAndFiles);
        await Idle(window);
        Assert.StartsWith("[", page.Category.Title);
        Assert.Equal("AccountsAndFiles", page.Noted()!.Part);
        window.Close();
        Languages.Use(null);
        // Version 0.7.36 wrote the title down.
        foreach (var part in new[] { "AccountsAndFiles", "Accounts and files" })
        {
            (_, window, page) = await Settings();
            page.PutBackWhenSeen(new() { Part = part });
            for (var i = 0; i < 50 && page.Awaited is not null; i++) await Task.Delay(20);
            Assert.Same(page.AccountsAndFiles, page.Category);
            window.Close();
        }
        // An explanation that is open is known by its English name. In English that can have the letter of a key marked in it, in another language never.
        foreach (var (english, shown) in new[] { ((string?)null, "Move _it"), ("Move it", "[Móvé ít]") })
        {
            (_, window, page) = await Settings();
            page.Choose(page.HowTo);
            await Idle(window);
            var line = AccountsPage.Parts(page.HowTo).OfType<SettingLine>().First(l => l.Named is Unfold);
            (line.English, line.Text) = (english, shown);
            ((Unfold)line.Named!).IsChecked = true;
            Assert.Equal(["Move it"], page.Noted()!.Opened);
            window.Close();
        }
    });

    [Fact]
    public void The_file_for_a_calendar_has_no_hidden_marks() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Right);
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        await model.RefreshAsync(asked: true);
        Assert.Contains(model.ResetRows().SelectMany(r => r.All), m => m.Words.Contains('\u200E'));
        var its = model.CalendarEntries();
        Assert.NotEmpty(its);
        Assert.All(its, e => Assert.DoesNotContain(e.Title + e.Text, c => c is '\u200E' or '\u200F'));
    });

    [Fact]
    public void A_saved_conversation_is_English_and_copied_steps_are_as_in_the_window() => TokensWindowTests.OnWindowThread(async () =>
    {
        const char mark = '¤';
        Languages.Use(PhraseBook.Made("de", false, t => mark + t));
        List<ChatStep> steps =
        [
            ChatModelTests.Step(0, StepKind.Prompt, "Why?"), ChatModelTests.Step(1, StepKind.Thinking, "Hm."), ChatModelTests.Step(2, StepKind.Command, "npm test", "Bash", "a"),
            ChatModelTests.Step(3, StepKind.Result, string.Join("\n", Enumerable.Repeat("line", 30)), "", "a", failed: true), ChatModelTests.Step(4, StepKind.Picture, "", "cart.png"),
            ChatModelTests.Step(5, StepKind.Note, "Hidden").Named(() => Phrase.Of("Added by the app")),
        ];
        var backend = new FakeBackend { Reading = _ => new(steps, true), ChatPicture = "none"u8.ToArray() };
        var model = new ChatModel(backend, ChatModelTests.Made with { Title = "" }, now: () => AppTests.Now) { Pause = TimeSpan.Zero, ShowsThinking = true };
        await model.ReadAsync();
        Assert.All(model.Rows.Select(r => r.Who).Append(model.Title).Append(model.Midway), t => Assert.Contains(mark, t));
        var folder = Directory.CreateTempSubdirectory("og-export-").FullName;
        try
        {
            foreach (var name in new[] { "a.html", "a.txt" })
            {
                var file = Path.Combine(folder, name);
                Assert.Contains(mark, await model.SaveAsync(file, new Progress<double>()));
                var its = File.ReadAllText(file);
                Assert.DoesNotContain(mark, its);
                foreach (var text in new[] { "You", "Claude, thinking", "Command: Bash", "Failed", "Picture: cart.png", "Added by the app", "Conversation without a title", "An earlier part of this conversation wasn’t found on this PC.", AppTests.Now.ToString("dddd", CultureInfo.InvariantCulture) }) Assert.Contains(text, its);
            }
            Assert.Contains("<summary>Result, ", File.ReadAllText(Path.Combine(folder, "a.html")));
        }
        finally { Directory.Delete(folder, true); }
        // The window goes on in its language.
        Assert.All(model.Rows, r => Assert.Contains(mark, r.Who));
        var copied = await model.CopyAsync(model.Rows);
        Assert.Contains(mark + "Failed", copied);
        Assert.Contains(mark + "Command", copied);
        Languages.Use(MadeUpLanguages.Right);
        var title = "Fix the total";
        title = Phrase.Of($"Before it was taken back: {title}");
        Assert.Contains('\u200E', title);
        Assert.EndsWith(" Fix the total", ChatExport.NameFor(title));
        Assert.DoesNotContain('\u200E', ChatExport.NameFor(title));
    });

    [Fact]
    public void A_colour_keeps_its_stripe_beside_its_translated_name() => TokensWindowTests.OnWindowThread(async () =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var model = new MainModel(new FakeBackend());
        await model.LoadAsync();
        var rows = model.Rows.Where(r => r.IsExtra).Take(2).ToList();
        foreach (var (dialog, first) in new (Window, int)[] { (new DetailsDialog(null, model, rows[0]), 1), (new SeveralDialog(null, model, rows), 2) })
        {
            (dialog.Left, dialog.WindowStartupLocation) = (-20_000, WindowStartupLocation.Manual);
            dialog.Show();
            var choice = (ComboBox)dialog.FindName("ColourChoice");
            choice.SelectedIndex = first;
            await Idle(dialog);
            Assert.Equal(AccountMarks.Colours[0], Assert.Single(TokensWindowTests.Inside<ColourStripe>(choice)).Colour);
            Assert.Contains(TokensWindowTests.Inside<TextBlock>(choice), t => t.Text.StartsWith("[Óchré"));
            dialog.Close();
        }
    });

    [Fact]
    public void A_language_can_be_tried_with_the_demo_only()
    {
        Assert.Equal("ar", Options.Parse(["--demo", "--language", "ar"]).Language);
        Assert.Throws<GraftException>(() => Options.Parse(["--language", "ar"]));
        Assert.Throws<GraftException>(() => Languages.Try("nowhere"));
        // It says so and ends, without a window for somebody who makes a picture.
        var (said, before) = (new StringWriter(), Console.Error);
        Console.SetError(said);
        try { Assert.Equal(1, Program.Main(["--demo", "--language", "nowhere", "--screenshot", "never.png"])); }
        finally { Console.SetError(before); }
        Assert.Contains("no language “nowhere”", said.ToString());
        Assert.Throws<GraftException>(() => Languages.Try(Path.Combine(Path.GetTempPath(), "omnigraft-no-such-file.po")));
        // A file wins over what is ready, as somebody looks at their own work.
        var file = Path.Combine(Directory.CreateTempSubdirectory("omnigraft-test-").FullName, "de.po");
        File.WriteAllText(file, Po.Of("de", ("Settings", "Einstellungen")));
        Languages.Try(file);
        Assert.Equal("Einstellungen", Phrase.Of("Settings"));
        Directory.Delete(Path.GetDirectoryName(file)!, true);
    }

    private static async Task Idle(Window window) => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    private static async Task<(MainModel Model, PageWindow Window, SettingsPage Page)> Settings()
    {
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        var page = new SettingsPage(model);
        var window = new PageWindow(page) { Left = -20_000, Top = 0, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Idle(window);
        return (model, window, page);
    }
}
