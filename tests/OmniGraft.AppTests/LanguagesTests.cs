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

    /// The areas that are done, by their files. Each new one adds its line here.
    private static readonly string[][] Areas =
    [
        // The menu of places.
        ["MainWindow", "MainWindow.Pages", "MenuPages", "OutPage", "KeyTip"],
        // Settings > Look. Of the page itself, only what stands around the categories, and this category.
        ["SettingsPage", "SettingsPage.Search", "SettingLine", "SettingFinder", "SettingStyles", "SchemeBox", "ColourBox", "BackgroundBox", "FontBox", "SizeAndTimeBox", "TrayIconBox", "PanelBox", "UsageKeyBox", "OrderBox", "PagesBox",
            "MainModel.Look", "MainModel.Colours", "MainModel.Panel", "MainModel.Tray", "MainModel.TrayMenu", "MainModel.Edge", "MainModel.Pages", "MainModel.Keys", "AnywhereKey", "UsageKey", "ZoomKeys", "ThemeFile", "Wallpaper", "WindowPaint", "MarkKey"],
        // Settings > Backup and reset > Several PCs.
        ["SyncBox", "SyncDialog", "SyncBackDialog", "SyncGroup", "SyncModel", "SyncMerge", "SyncState", "SyncFiles", "MainModel.Sync"],
        // Add account > Use a folder you have.
        ["FolderDialog", "MainModel.Folder"],
        ["MadeFilesWindow", "MadeFilesModel", "ChatModel.Files", "ChatWindow.Files", "Backend.Files"],
        // Continuing a conversation in another app.
        ["HandOverDialog", "HandOverModel"],
    ];
    private static readonly string[] CategoriesDone = ["Look"];
    /// Names inside the program, which nobody sees.
    private static readonly string[] NoTexts = ["Segoe Fluent Icons, Segoe MDL2 Assets", "OmniGraft shortcut", "Glyph", "Media", "Words", "Ink", "Keys", "For", "Text", "Also", "OmniGraft settings"];

    private static (List<TextsInCode.Text> Known, List<TextsInCode.Text> Loose) Texts()
    {
        var (known, loose) = (new List<TextsInCode.Text>(), new List<TextsInCode.Text>());
        var done = Areas.SelectMany(a => a).ToHashSet();
        foreach (var file in Directory.GetFiles(TextsInCode.Source(), "*", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]")))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".xaml") && done.Contains(name[..^5]))
                TextsInCode.ReadXaml(XDocument.Load(file).Root!, name, known, loose, p => p.Name.LocalName == "SettingCategory" && !CategoriesDone.Contains(p.Attributes().FirstOrDefault(a => a.Name.LocalName == "Name")?.Value));
            if (!name.EndsWith(".cs") || name == "Phrases.cs") continue;
            var others = new List<TextsInCode.Text>();
            TextsInCode.Read(File.ReadAllText(file).ReplaceLineEndings("\n"), name, known, others);
            if (done.Contains(name.Replace(".xaml.cs", "").Replace(".cs", ""))) loose.AddRange(others);
            // Wrong in every file, but for the one that translates what stands in XAML.
            else if (name != "Languages.cs") loose.AddRange(others.Where(t => t.Kind == TextsInCode.Misused));
        }
        return (known, loose);
    }

    /// All of them at once, as each is one more text to write.
    private static void None(IEnumerable<string> wrong) => Assert.True(!wrong.Any(), string.Join("\n", wrong.Distinct()));

    [Fact]
    public void The_areas_that_are_done_have_no_text_that_nobody_can_translate() =>
        None(Texts().Loose.Where(t => !NoTexts.Contains(t.Its)).Select(t => $"{t.File}: {t.Its}"));

    [Fact]
    public void A_language_that_is_ready_has_every_text_of_the_areas_that_are_done_and_none_has_another()
    {
        var known = Texts().Known.Select(t => t with { Its = t.Its.Replace("_", "") }).Append(new("", ", ")).ToList();
        // So that a reader of code that finds nothing doesn't pass.
        Assert.True(known.Count > 350, $"{known.Count}");
        Assert.Contains("ar", Languages.Files);
        foreach (var code in Languages.Files)
        {
            var book = Languages.Read(code);
            Assert.Equal(code, book.Code);
            var (wrong, missing) = Look(book, known, Languages.Ready.Contains(code));
            foreach (var text in missing) output.WriteLine(text);
            None(wrong);
        }
    }

    /// Whoever changes an English text needn't know the languages that nobody can choose yet. What is missing there is English, and stands in what the test says.
    private static (IReadOnlyList<string> Wrong, IReadOnlyList<string> Missing) Look(PhraseBook book, IReadOnlyList<TextsInCode.Text> known, bool isReady)
    {
        var code = book.Code;
        var wrong = book.Problems.Select(p => $"{code}: {p}").Concat(book.Unread.Except(book.Texts).Select(t => $"{code} calls a text unread that it doesn't have: {t}"))
            .Concat(book.Texts.Except(known.Select(t => t.Its)).Select(t => $"{code} has a text that isn't in OmniGraft any more: {t}")).ToList();
        // None and the forms for parts of a number are only for languages that have them, and nothing is ever said of none here.
        var needed = Enumerable.Range(1, 200).Select(n => PhraseBook.PluralOf(code, n)).Distinct().ToList();
        var missing = known.Where(t => !book.Texts.Contains(t.Its)).Select(t => $"{code} doesn't know, from {t.File}: {t.Its}")
            .Concat(known.Where(t => t.Counts && book.Texts.Contains(t.Its)).SelectMany(t => needed.Where(f => !book.Has(t.Its, f)).Select(f => $"{code} has no form “{f}” for: {t.Its}"))).Distinct().ToList();
        if (!isReady) return (wrong, missing);
        if (!book.IsReadByNative) wrong.Add($"{code} can be chosen, and nobody who grew up with it has read it");
        return ([.. wrong, .. missing], []);
    }

    [Fact]
    public void Only_a_language_that_can_be_chosen_has_to_be_complete_and_read()
    {
        TextsInCode.Text[] known = [new("A.cs", "One"), new("A.cs", "Two"), new("A.cs", "{count} days", true)];
        static PhraseBook Book(bool isRead, string more = "") => PhraseBook.Read($$$"""{"language":"T","code":"de","readByNative":{{{(isRead ? "true" : "false")}}},"texts":{"One":"Eins","{count} days":"{count} Tage"{{{more}}} } }""");
        string[] missing = ["de doesn't know, from A.cs: Two", "de has no form “One” for: {count} days"];
        var (wrong, only) = Look(Book(false), known, isReady: false);
        Assert.Empty(wrong);
        Assert.Equal(missing, only);
        Assert.Equal(missing, Look(Book(true), known, isReady: true).Wrong);
        Assert.Equal(["de can be chosen, and nobody who grew up with it has read it", .. missing], Look(Book(false), known, isReady: true).Wrong);
        Assert.Equal(["de has a text that isn't in OmniGraft any more: Old"], Look(Book(false, ",\"Old\":\"Alt\""), known, isReady: false).Wrong);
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
        Phrase.Book = PhraseBook.Read("""{"language":"T","code":"de","texts":{"Show":"Zeigen","Show [what is listed]":"Anzeige","Zeigen":"falsch","Link":"Verweis"}}""");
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
    public void The_menu_behind_a_button_of_a_page_is_translated() => TokensWindowTests.OnWindowThread(() =>
    {
        Languages.Use(MadeUpLanguages.Long);
        var backend = new DemoBackend();
        var all = backend.Accounts().ToList();
        var page = new TokensPage(new TokensModel(backend, () => all, () => DateTimeOffset.Now, default));
        // The page isn't translated yet and does this itself later.
        Languages.Dress(page);
        var items = ((Button)page.FindName("MoreButton")).ContextMenu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(5, items.Count);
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
        var texts = """{"language":"T","code":"de","texts":{"in {0} h {1} min":"noch {0} Std. {1} Min.","in {0} d {1} h":"noch {0} T. {1} Std.","in {0} min":"noch {0} Min.","in under a minute":"gleich","Resets in {0} h {1} min":"Neu in {0} Std. {1} Min."}}""";
        Assert.Equal("in 3 h 5 min", Wording.In(now.AddMinutes(185), now));
        Phrase.Book = PhraseBook.Read(texts);
        Assert.Equal(("noch 3 Std. 5 Min.", "noch 2 T. 1 Std.", "noch 7 Min.", "gleich"), (Wording.In(now.AddMinutes(185), now), Wording.In(now.AddHours(49), now), Wording.In(now.AddMinutes(7), now), Wording.In(now.AddSeconds(7), now)));
        Assert.Equal("Neu in 3 Std. 5 Min.", Wording.ResetsIn(now.AddMinutes(185), now));
        Phrase.Book = null;
        // As a part of a sentence, English has the same words with a small letter.
        foreach (var left in new[] { 0, 0.4, 72 }) Assert.Equal((Wording.Left(left).ToLowerInvariant(), Wording.Used(left).ToLowerInvariant()), (Wording.Within(left, false), Wording.Within(left, true)));
    }

    [Fact]
    public void No_text_is_cut_or_looked_for_by_its_English_words()
    {
        var wrong = new Regex("""\.(?:StartsWith|EndsWith|Contains|IndexOf|Replace|Split|TrimStart|TrimEnd)\("(?:[A-Z][a-z]+[^"]*|[a-z]+ [^"]*| [a-z]+ ?)"|\["[^"]+"\.Length|[!=]= "[A-Z][a-z]+[^"]*["]|"[A-Z]" \+ \w+\[\d|Wording\.(?:Left|Used)\(.*\)\.ToLower|Levels\.Text\(.*\)\.ToLower|char\.ToLowerInvariant\(\w+\[0\]\) ?\+|\{char\.ToLowerInvariant\(\w+\[0\]\)\}""");
        foreach (var its in new[] { "said.StartsWith(\"Ready\"", "text[\"Resets \".Length..]", "if (a == \"Saved.\")", "\"A\" + old[2..]", "Wording.Left(l.Remaining).ToLowerInvariant()", "{char.ToLowerInvariant(used[0])}{used[1..]}" }) Assert.Matches(wrong, its);
        // Names inside the program, and what others wrote: names of tools, files and plans.
        string[] fine = ["Name == \"", "Names == \"", "Tool == \"Bash\"", "Tool != \"Bash\"", "version != \"Version\"", "StartsWith(\"Copyright\"", "[\"https://\".Length", "name == \"OmniGraft\"", "Plan == \"Free\"", "\"Weekly\"", "bytes."];
        var found = Directory.GetFiles(Path.Combine(TextsInCode.Source(), "OmniGraft.App"), "*.cs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]"))
            .SelectMany(f => File.ReadAllLines(f).Where(l => wrong.Matches(l).Any(m => !fine.Any(x => l[Math.Max(0, m.Index - 12)..(m.Index + m.Length)].Contains(x)))).Select(l => $"{Path.GetFileName(f)}: {l.Trim()}")).ToList();
        None(found.Where(f => !CutLater.Any(f.StartsWith)));
        // One that is mended leaves the list.
        None(CutLater.Where(c => !found.Any(f => f.StartsWith(c))));
    }
    /// Texts that aren't translated yet and will break when they are. Whoever translates the area gives the code something else to go by, such as a state.
    private static readonly string[] CutLater =
    [
        "ChatsModel.cs: internal static string LowerTimeOf", "Dictation.cs: public string StateSign", "LimitWindow.xaml.cs: var answers =", "MainModel.cs: if (row.Asked == \"Refreshing…\")", "MainModel.cs: row.Soon =", "MainModel.cs: if (row.Asked != \"Refreshing…\")",
        "MainModel.Several.cs: if (row.Asked == \"Refreshing…\")", "Messages.cs: MainWindow.Tell(text, said == \"Copied\"", "PlacesDialog.xaml.cs: if (Answer == \"Saved.\")", "PlacesDialog.xaml.cs: e.Cancel |= line.Answer", "Rows.cs: public string Opened", "StatusLineDialog.xaml.cs: Texts.ItemsSource =",
        // The first letter is made small, or all of them.
        "HowTo.cs: private static string ForClaude", "LevelsDialog.xaml.cs: new(Levels.Usual", "LimitDetail.cs: yield return new(\"Left and used\"", "LimitPast.cs: string Small", "Rows.cs: public string SpokenMark",
        "StatusLineDialog.xaml.cs: private string For", "StatusLineDialog.xaml.cs: public string CopySpoken", "StorageModel.cs: public string LeftNote", "SubscriptionText.cs: return $\"In your own list", "TokensModel.cs: public MarkKey? PlansMark",
    ];

    [Fact]
    public void A_text_that_stands_for_two_kinds_of_things_has_been_decided_on()
    {
        // “Restore” over a card and on a button are two words in many languages. Those here are the same thing in both places.
        string[] same = [];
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
        // Remove this test's first line with the first language that is released.
        Assert.Empty(Languages.Ready);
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
        Languages.Use(Languages.Read("ar"));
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
        Assert.Throws<GraftException>(() => Languages.Try(Path.Combine(Path.GetTempPath(), "omnigraft-no-such-file.json")));
        // A file wins over what is ready, as somebody looks at their own work.
        var file = Path.Combine(Directory.CreateTempSubdirectory("omnigraft-test-").FullName, "de.json");
        File.WriteAllText(file, """{ "language": "Deutsch", "code": "de", "texts": { "Settings": "Einstellungen" } }""");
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
