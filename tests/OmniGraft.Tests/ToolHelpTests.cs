using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>What an assistant is told about a tool, and how it is started. No assistant is.</summary>
[Collection(ProcessEnvironment.Name)]
public sealed class ToolHelpTests : IDisposable
{
    private const string Ask = "Look why the command is missing.";
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    public ToolHelpTests() => store = new(temp.At("store"));
    public void Dispose() => temp.Dispose();

    [Fact]
    public void Each_app_is_told_to_ask_before_changes()
    {
        string Line(Provider app) => string.Join(' ', ToolHelp.Arguments(app, Ask));
        Assert.Equal("--permission-mode default " + Ask, Line(Provider.Claude));
        Assert.Equal("--sandbox read-only --ask-for-approval on-request " + Ask, Line(Provider.ChatGpt));
        Assert.Equal("--permission-mode default " + Ask, Line(Provider.Grok));
        Assert.StartsWith("--settings {", Line(Provider.Antigravity));
        Assert.Contains("\"request-review\"", Line(Provider.Antigravity));
        Assert.EndsWith(" --prompt-interactive " + Ask, Line(Provider.Antigravity));
        foreach (var app in new[] { Provider.Claude, Provider.ChatGpt, Provider.Grok, Provider.Antigravity }) Assert.Equal(Ask, ToolHelp.Arguments(app, Ask)[^1]);
        // It has no level that asks.
        var kimi = store.Add(Provider.Kimi, "work");
        Assert.False(ToolHelp.Can(kimi));
        Assert.Contains("ask before each change", ToolHelp.WhyNot(kimi, Ask));
    }

    [Fact]
    public void What_was_chosen_for_the_terminals_of_the_account_does_not_go_along()
    {
        var work = store.Add(Provider.Claude, "work");
        var starts = new AccountStarts(store.Root);
        starts.Save(work, new() { Options = "--dangerously-skip-permissions" });
        Assert.Contains("--dangerously-skip-permissions", Launcher.TerminalPlan(work, "x", [], starts, _ => { }).Arguments);
        Assert.Equal(["--permission-mode", "default", Ask], Launcher.TerminalPlan(work, "x", ToolHelp.Arguments(Provider.Claude, Ask), starts, _ => { }).Arguments);
    }

    [Theory]
    [InlineData("")] [InlineData("  \n ")] [InlineData("--dangerously-skip-permissions now")] [InlineData("/login now")] [InlineData("!calc now")] [InlineData("login")] [InlineData("one \u001b[2J two")] [InlineData("one \0 two")]
    public void What_the_app_could_take_for_something_else_is_refused(string prompt) => Assert.NotNull(ToolHelp.WhyNot(store.Add(Provider.Claude, "work"), prompt));

    [Fact]
    public void A_long_text_and_an_account_for_limits_only_are_refused()
    {
        var work = store.Add(Provider.Claude, "work");
        Assert.Null(ToolHelp.WhyNot(work, Ask));
        Assert.Null(ToolHelp.WhyNot(work, "a " + new string('b', ToolHelp.LongestPrompt - 2)));
        Assert.Contains("4,000", ToolHelp.WhyNot(work, "a " + new string('b', ToolHelp.LongestPrompt - 1)));
        Assert.NotNull(ToolHelp.WhyNot(work with { LimitsOnly = true }, Ask));
    }

    [Theory]
    [InlineData(@"C:\a\claude.cmd", false)] [InlineData(@"C:\a\CLAUDE.BAT", false)] [InlineData(@"C:\a\claude.exe", true)]
    public void A_script_gets_no_text(string exe, bool fits)
    {
        if (fits) Assert.Equal(exe, ToolHelp.Checked(Provider.Claude, exe));
        else Assert.Contains("is a script", Assert.Throws<GraftException>(() => ToolHelp.Checked(Provider.Claude, exe)).Message);
    }

    [Theory]
    [InlineData("a")] [InlineData("say \"hi\" & calc | %PATH% ^ ; $(calc) `n 'x' <>")] [InlineData("first\r\nsecond\tthird")] [InlineData("ÿþ ~~~ ‘é’ 😀")]
    public void The_text_comes_through_in_plain_signs(string prompt)
    {
        var word = ToolHelp.Written(prompt);
        Assert.Matches("^p[A-Za-z0-9_-]+$", word);
        Assert.Equal(prompt, ToolHelp.Read(word));
    }

    [Theory]
    [InlineData("")] [InlineData("p")] [InlineData("aGk")] [InlineData("p***")] [InlineData("p_w")] [InlineData("pabcde")]
    public void A_damaged_text_starts_nothing(string word) => Assert.Throws<GraftException>(() => ToolHelp.Read(word));

    [Fact]
    public void A_finding_is_told_without_names_emails_or_folders_of_the_person()
    {
        var account = store.Add(Provider.Claude, "secret-name");
        var its = new HealthFinding(HealthLevel.NeedsYou, @"C:\Users\some body\.claude can't be written", @"It belongs to made.up@example.com. Look at c:\users\other\x, C:/Users/third/y and C:\Users\some body.",
            new(HealthPlace.ByHand, "", "Close the app.")) { Accounts = [account], File = @"C:\Users\some body\secret-file.json" };
        var text = ToolHelp.PromptFor(its, @"C:\Users\some body");
        Assert.Contains(@"%USERPROFILE%\.claude can't be written", text);
        Assert.Contains("Close the app.", text);
        foreach (var hidden in new[] { "some body", "other", "third", "example.com", "secret-name", "secret-file" }) Assert.DoesNotContain(hidden, text);
        Assert.Contains("Ask me before you install, change or delete anything.", text);
        Assert.Null(ToolHelp.WhyNot(account, text));
    }

    [Fact]
    public void A_missing_command_is_told_with_the_line_of_its_maker_and_a_server_with_the_ssh_of_the_person()
    {
        var work = store.Add(Provider.Claude, "work");
        foreach (var app in Enum.GetValues<Provider>())
        {
            var (here, there) = (ToolHelp.PromptForMissing(app, onServer: false), ToolHelp.PromptForMissing(app, onServer: true));
            Assert.Contains(Commands.InstallLine(app), here);
            // That line is for Windows.
            Assert.DoesNotContain(Commands.InstallLine(app), there);
            Assert.Contains(ToolHelp.ServerNote, there);
            Assert.DoesNotContain("ssh", here);
            foreach (var text in new[] { here, there }) Assert.Null(ToolHelp.WhyNot(work, text));
        }
    }
}
