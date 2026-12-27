using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Kimi and Grok in the full-screen view: only a command in a terminal is known of them, and no limits yet.
public sealed class ScreenNewerAppsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);

    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Local));
    private static Account Of(Provider app, string name = "Work") => new() { Provider = app, Name = name, DataDir = $@"C:\x\{app}\{name}", HomeDir = $@"C:\x\{app}\{name}\home", Created = Now };
    private static ScreenAccount With(Provider app, double left) => new(Of(app), true, "me@example.com", new(Now, [new("Weekly", left, Now.AddDays(3))]), WasAsked: true);

    private static ScreenModel Shown(params ScreenAccount[] accounts)
    {
        var model = new ScreenModel();
        model.Take(new JsonObject());
        model.Take(accounts);
        return model;
    }
    private static string Text(ScreenModel model, int width = 80) => string.Join("\n", model.Render(width, 24, Now).Select(l => l.Text));
    /// Sentences go on in the next line.
    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");
    private static ScreenWork? Press(ScreenModel model, char key) => model.Press(new(key, 0, false, false, false));

    [Fact]
    public void All_five_apps_fit_into_a_usual_terminal()
    {
        var model = Shown(With(Provider.Claude, 25), With(Provider.ChatGpt, 60), With(Provider.Antigravity, 90), new(Of(Provider.Kimi), WasAsked: true), new(Of(Provider.Grok), WasAsked: true));
        for (var i = 0; i < 5; i++, model.Press(new('\0', ConsoleKey.DownArrow, false, false, false)))
        {
            var lines = model.Render(80, 24, Now);
            Assert.InRange(lines.Count, 1, 24);
            Assert.All(lines, l => Assert.InRange(Cells.Width(l.Text), 0, 79));
            Assert.Single(lines, l => l.Text.StartsWith("> Work"));
            Assert.DoesNotContain(lines, l => l.Text.EndsWith("...") || l.Text.Contains("make the window higher"));
            Assert.Equal(["Claude", "ChatGPT", "Antigravity", "Kimi", "Grok"], lines.Select(l => l.Text).Where(t => Enum.GetValues<Provider>().Any(p => t == Providers.Label(p))));
        }
    }

    [Theory]
    [InlineData(Provider.Kimi, false, false)] [InlineData(Provider.Kimi, true, false)] [InlineData(Provider.Kimi, true, true)]
    [InlineData(Provider.Grok, false, false)] [InlineData(Provider.Grok, true, false)] [InlineData(Provider.Grok, true, true)]
    public void Limits_that_cannot_be_read_yet_are_neither_awaited_nor_zero(Provider app, bool wasAsked, bool isPaused)
    {
        foreach (var width in new[] { 60, 80 })
        {
            var text = Text(Shown(new ScreenAccount(Of(app) with { Paused = isPaused }, WasAsked: wasAsked)), width);
            // Nobody can tell whether a terminal is open, so no question mark waits for an answer either.
            Assert.Matches(@"(?m)^> Work +-  +can't be read yet$", text);
            Assert.Contains($"OmniGraft can't read the limits of {Providers.Label(app)} yet.", Flat(text));
            Assert.DoesNotMatch("%|reading|being read|are known|checks are off|as you chose", text);
        }
    }

    [Theory]
    [InlineData(Provider.Kimi, "kimi")]
    [InlineData(Provider.Grok, "grok")]
    public void Keys_for_a_window_say_what_works_instead(Provider app, string word)
    {
        foreach (var account in new[] { Of(app), new Account { Provider = app, Name = Account.DefaultName } })
        {
            var model = Shown(new ScreenAccount(account));
            Assert.Null(Press(model, 'o'));
            Assert.Contains($"omnigraft run {word} <name>", Flat(Text(model)));
            Assert.Contains($"omnigraft login {word} <name>", Flat(Text(model)));
            // Nothing is asked about what can't be done.
            Assert.Null(Press(model, 'c'));
            Assert.Contains("Close them there.", Flat(Text(model)));
            Assert.DoesNotContain("Y yes", Text(model));
            Assert.Null(Press(model, 'w'));
            Assert.Contains($"web page as an account of {Providers.Label(app)} yet", Flat(Text(model)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Their_limits_are_never_asked_for(bool hasOther)
    {
        var (terminal, asked, looks) = (new Screen(), new ConcurrentBag<Account>(), 0);
        List<ScreenAccount> all = [new(Of(Provider.Kimi)), new(Of(Provider.Grok))];
        if (hasOther) all.Add(new(Of(Provider.Claude)));
        var view = ScreenView.ShowAsync(terminal, new(), new(() => [], () => all, (whom, _) =>
        {
            foreach (var account in whom) asked.Add(account);
            Interlocked.Increment(ref looks);
            return Task.FromResult<IReadOnlyList<WatchedLimits>>([.. whom.Select(a => new WatchedLimits(a, null, null))]);
        }, _ => Task.FromResult(new Outcome(""))), default);
        await Until(() => looks > 0 && terminal.Text.Contains("> Work"), "the first look");
        // The answer of the first look must have been taken, or R has nothing to do yet.
        if (hasOther) await Until(() => terminal.Text.Contains("no limits are known"), "the first answer");
        else await Task.Delay(200);
        terminal.Keys.Enqueue(new('r', 0, false, false, false));
        if (hasOther) await Until(() => looks > 1, "the second look");
        else await Until(() => terminal.Text.Contains("No account here has limits that OmniGraft can read yet."), "what R says");
        terminal.Keys.Enqueue(new('q', 0, false, false, false));
        await view.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.All(asked, a => Assert.Equal(Provider.Claude, a.Provider));
        Assert.Equal(hasOther, !asked.IsEmpty);
    }

    [Fact]
    public void Their_own_accounts_are_listed_only_for_who_has_them()
    {
        var store = new AccountStore(root);
        store.Add(Provider.Grok, "Work");
        var all = ScreenView.Find(store, new(root));
        foreach (var app in new[] { Provider.Kimi, Provider.Grok }) Assert.Equal(Apps.IsHere(app), all.Any(a => a.Account.Provider == app && a.Account.IsDefault));
        Assert.Equal(3, all.Count(a => a.Account.IsDefault && AppParts.HasDesktop(a.Account.Provider)));
        // Not "closed", as nobody knows.
        Assert.Null(all.Single(a => a.Account is { Provider: Provider.Grok, Name: "Work" }).IsOpen);
    }

    [Fact]
    public async Task Adding_one_says_how_to_sign_in()
    {
        var worker = new ScreenWorker(root, "1.2.3", a => $"{Providers.Label(a.Provider)} ({a.Name})", null);
        foreach (var app in new[] { "kimi", "grok" })
        {
            var its = await worker.DoAsync(new(Do.Add, Text: $"{app} Second"));
            Assert.False(its.IsProblem, its.Say);
            Assert.Contains($"omnigraft login {app} Second", its.Say);
            Assert.DoesNotContain("press O", its.Say);
        }
        Assert.Contains("claude, chatgpt, antigravity, kimi and grok", (await worker.DoAsync(new(Do.Add, Text: "kimi"))).Say);
    }

    /// The choices about Kimi and Grok stand beside those that an older version knows. The command changes one choice and leaves them.
    [Fact]
    public void A_choice_in_a_terminal_keeps_what_was_chosen_about_them()
    {
        const string beside = """{"AppOrder":["Grok","Claude","ChatGpt","Antigravity","Kimi"],"HiddenApps":["Kimi"]}""", order = """["Claude","ChatGpt","Antigravity"]""";
        File.WriteAllText(SettingsFile.PathIn(root), $$"""{ "AppOrder": {{order}}, "HiddenApps": [], "WithNewerApps": {{beside}} }""");
        var theme = SettingTable.Find("theme")!;
        SettingsFile.Change(root, theme, theme.Find("dark")!, "1.2.3");
        var saved = JsonNode.Parse(File.ReadAllText(SettingsFile.PathIn(root)))!;
        Assert.Equal(("Dark", beside, order), (saved["Theme"]!.GetValue<string>(), saved["WithNewerApps"]!.ToJsonString(), saved["AppOrder"]!.ToJsonString()));
    }

    private static async Task Until(Func<bool> isSo, string what)
    {
        for (var waited = Stopwatch.StartNew(); !isSo(); await Task.Delay(20)) Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), what);
    }

    private sealed class Screen : ITerminal
    {
        private readonly StringBuilder written = new();
        public ConcurrentQueue<ConsoleKeyInfo> Keys { get; } = new();
        public string Text { get { lock (written) return written.ToString(); } }
        public (int Width, int Height) Size => (80, 24);
        public bool HasKey => !Keys.IsEmpty;
        public ConsoleKeyInfo ReadKey() => Keys.TryDequeue(out var key) ? key : default;
        public void Write(string text) { lock (written) written.Append(text); }
    }
}
