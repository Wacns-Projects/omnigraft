using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using OmniGraft.App;
using OmniGraft.Core;
using Velopack.Locators;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>That the language is known before the first text, and that what is compared or goes to the omnigraft command stays English.</summary>
[Collection("Look")]
public sealed class LanguageStartTests : IDisposable
{
    public LanguageStartTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly (CultureInfo Now, CultureInfo? Later) before = (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture);
    private readonly IReadOnlyList<string> ready = Languages.Ready;
    private readonly Func<InternetChoice> choice = Internet.Choice;
    private readonly string folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private string Place => Path.Combine(folder, "settings.json");

    public void Dispose()
    {
        Languages.Use(null);
        (Languages.Ready, Internet.Choice) = (ready, choice);
        (CultureInfo.CurrentCulture, CultureInfo.DefaultThreadCurrentCulture) = before;
        (MainModel.ForCallers, MainModel.ForWork) = (TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(15));
        Directory.Delete(folder, true);
    }

    [Theory]
    [InlineData("""{ "Theme": "Dark", "Language": "ar" }""", "ar")]
    [InlineData("""{ "Theme": "Dark" }""", "")]
    [InlineData("""{ "Language": null }""", "")]
    [InlineData("""{ "Language": 5 }""", "")]
    [InlineData("""{ "Language": "ar" """, "")]
    [InlineData("[]", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void The_language_is_read_from_the_settings_whatever_is_in_them(string? file, string chosen)
    {
        if (file is not null) File.WriteAllText(Place, file);
        Assert.Equal(chosen, Languages.Chosen(folder));
        // It only looks.
        Assert.Equal(file is null ? [] : [Place], Directory.GetFileSystemEntries(folder));
        if (file is not null) Assert.Equal(file, File.ReadAllText(Place));
    }

    [Fact]
    public void Settings_that_another_program_holds_dont_stop_the_start()
    {
        File.WriteAllText(Place, """{ "Language": "ar" }""");
        using (new FileStream(Place, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Equal("", Languages.Chosen(folder));
        Assert.Equal("ar", Languages.Chosen(folder));
        Assert.Equal("", Languages.Chosen(Path.Combine(folder, "nowhere")));
    }

    [Fact]
    public void A_restore_at_the_start_can_bring_another_language()
    {
        Languages.Ready = ["ar"];
        CultureInfo.CurrentCulture = new("de-DE");
        File.WriteAllText(Place, """{ "Language": "ar" }""");
        Languages.StartFrom(folder);
        Assert.Equal(("ar", "ar"), (Phrase.Book?.Code, CultureInfo.CurrentCulture.TwoLetterISOLanguageName));
        File.WriteAllText(Place, """{ "Language": "en" }""");
        Languages.StartFrom(folder);
        Assert.Equal((null, "de-DE", null), (Phrase.Book, CultureInfo.CurrentCulture.Name, CultureInfo.DefaultThreadCurrentCulture));
    }

    /// The order can't be seen from outside while no language is ready, so it is read in the code.
    [Fact]
    public void The_program_knows_its_language_before_it_makes_a_text()
    {
        var code = File.ReadAllText(Path.Combine(TextsInCode.Source(), "OmniGraft.App", "Program.cs")).ReplaceLineEndings("\n");
        string Body(string from) => code[code.IndexOf(from, StringComparison.Ordinal)..] is var rest ? rest[..rest.IndexOf("\n    }\n", StringComparison.Ordinal)] : "";
        static void InOrder(string text, params string[] parts)
        {
            var at = 0;
            foreach (var part in parts) { var next = text.IndexOf(part, at, StringComparison.Ordinal); Assert.True(next >= 0, part); at = next + part.Length; }
        }
        const string starts = "Languages.StartFrom(AccountStore.DefaultRoot)";
        var main = Body("public static int Main(");
        InOrder(main, "IsLinkMisused(args)", starts, "Phrase.Of(", "if (!args.Contains(\"--demo\")) " + starts, "Options.Parse(args)", "options.Open is", "RunsAsAdministrator(", "RunOnce(");
        Assert.True(main.IndexOf(starts, StringComparison.Ordinal) < main.IndexOf("Phrase.", StringComparison.Ordinal));
        // The errors of a restore are made while it runs, and the window makes texts as soon as there is a model.
        InOrder(Body("private static int RunOnce("), ".Start();", "if (began is not null) " + starts, "return Run(");
        Assert.DoesNotContain("Languages.Start", Body("private static int Run("));
    }

    /// Long puts an accent on each text that goes through Phrase.
    private static void IsTranslated(string text, params string[] english)
    {
        Assert.EndsWith("]", text);
        foreach (var its in english) Assert.DoesNotContain(its, text);
    }

    [Fact]
    public async Task Why_OmniGraft_is_offline_is_said_in_the_language()
    {
        Languages.Use(MadeUpLanguages.Long);
        var backend = new FakeBackend { NewVersion = "9.0.0" };
        backend.LoadSettings().Offline = true;
        var model = new MainModel(backend);
        await model.LoadAsync();
        await model.CheckForUpdateAsync(asked: true);
        foreach (var text in new[] { model.WhyOffline, model.OfflineNote, model.UpdateStatus, HealthCheck.AsksWith(new() { Offline = true }) }) IsTranslated(text, "stay offline");
        // Two of them are compared by the app.
        Assert.Equal(InternetChoice.IsOffline, model.Settings.Internet.Refusal);
        var demo = new DemoBackend();
        demo.LoadSettings().ProxyUse = ProxyUse.Own;
        IsTranslated((await demo.TestConnectionAsync(default)).Meaning, "Your own proxy", "Nothing was asked");
        Internet.Choice = () => new() { Offline = true };
        var updates = new Updates(new TestVelopackLocator("OmniGraft", "0.1.0", folder, folder, folder, Path.Combine(folder, "Update.exe")));
        IsTranslated((await Assert.ThrowsAsync<NoConnectionException>(() => updates.FindAsync())).Message, "stay offline");
        model.Quit();
    }

    [Theory]
    [InlineData("work", "OmniGraft is in the middle of something")]
    [InlineData("dialog", "A dialog or another window of OmniGraft is open")]
    [InlineData("check", "The open OmniGraft couldn't check for updates.")]
    public async Task The_command_is_answered_in_English_and_the_window_in_its_language(string what, string says)
    {
        Languages.Use(MadeUpLanguages.Long);
        (MainModel.ForCallers, MainModel.ForWork) = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(200));
        var backend = new FakeBackend { NewVersion = "9.0.0" };
        var model = new MainModel(backend);
        await model.LoadAsync();
        void Begin() { if (what == "work") model.Awake.Choice = 2; else model.HasDialog = () => true; }
        if (what == "check") (backend.CheckAnswer = new()).SetException(new GraftException(Phrase.Of("GitHub couldn't be reached to check for updates. Try again later.")));
        else Begin();
        var answer = await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.0.0"));
        Assert.False(answer.Done);
        Assert.StartsWith(says, answer.Say);
        if (what != "check")
        {
            (model.Awake.Choice, model.HasDialog) = (0, () => false);
            Assert.True((await model.AnswerCommandAsync(new(AppAsk.Update, Value: "9.0.0") { Callers = [Environment.ProcessId] })).Done);
            Begin();
            for (var i = 0; !model.UpdateFailed; i++) { Assert.True(i < 1000); await Task.Delay(5); }
            IsTranslated(model.UpdateStatus, says);
        }
        model.Quit();
    }

    [Fact]
    public void A_demo_opens_in_the_language_of_the_window()
    {
        var scene = DemoScenes.All[0];
        Assert.DoesNotContain("--language", DemoScenes.Options(scene, Theme.System, 1));
        Languages.Use(Languages.Read("ar"));
        Assert.Equal("ar", Options.Parse([.. DemoScenes.Options(scene, Theme.System, 1)]).Language);
    }

    /// TooLong chooses its sentence by what the command was to do, in English. A translated word would find none of them.
    [Fact]
    public void What_a_command_was_to_do_is_told_apart_by_plain_words()
    {
        var core = Directory.GetFiles(Path.Combine(TextsInCode.Source(), "OmniGraft.Core"), "*.cs").Select(File.ReadAllText).ToList();
        var chooses = Regex.Match(string.Join("\n", core), @"string TooLong\(string app, string aim\) => aim switch\s*\{(.*?)\};", RegexOptions.Singleline).Groups[1].Value;
        var aims = Regex.Matches(chooses, "\"([^\"]+)\" =>").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("sign in", aims);
        Assert.All(aims, a => Assert.Contains(core, c => Regex.IsMatch(c, $"(?:, |aim: )\"{a}\"")));
    }
}
