using System.Diagnostics;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The console of Windows itself, with the programs of Windows in it.
public sealed class PseudoTerminalTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly StringBuilder said = new();
    private readonly List<PseudoTerminal> open = [];
    private string Said { get { lock (said) return said.ToString(); } }

    public void Dispose()
    {
        foreach (var its in open) { its.CloseAsync().Wait(TimeSpan.FromSeconds(20)); }
        Files.DeleteTree(folder);
    }

    private PseudoTerminal Start(string more = "", int readSize = 16384, bool draws = true)
    {
        var plan = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { WorkingDirectory = folder, Arguments = $"/d /q /k \"prompt $G{more}\"" };
        plan.Environment["MADE_UP"] = "of the test";
        PseudoTerminal? its = null;
        // What comes before it is known here is little.
        its = PseudoTerminal.Start(plan, 80, 25, text => { lock (said) said.Append(text); if (draws) Volatile.Read(ref its)?.Acknowledge(text.Length); }, readSize);
        open.Add(its);
        return its;
    }

    private static async Task Until(Func<bool> done, string what = "") { for (var i = 0; !done(); i++) { Assert.True(i < 600, what); await Task.Delay(50); } }

    [Fact]
    public async Task What_is_typed_reaches_the_program_and_its_exit_code_comes_back()
    {
        var its = Start();
        its.Write("echo [%MADE_UP%] & cd\r");
        await Until(() => Said.Contains("[of the test]") && Said.Contains(Path.GetFileName(folder)), Said);
        its.Resize(101, 31);
        its.Write("mode con\r");
        await Until(() => Said.Contains("101") && Said.Contains("31"), Said);
        // What it says is there a moment before it is gone.
        await Until(() => !its.HasMore);
        Assert.False(its.Ended.IsCompleted);
        its.Write("echo the last words & exit 7\r");
        Assert.Equal(7, await its.Ended.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Contains("the last words", Said);
        // Nothing of it throws afterwards.
        its.Write("x"); its.Resize(10, 10); its.Acknowledge(5);
        Assert.False(its.HasMore || its.Has(Environment.ProcessId));
        await its.CloseAsync();
    }

    [Fact]
    public async Task A_sign_that_comes_in_parts_stays_whole()
    {
        File.WriteAllText(Path.Combine(folder, "signs.txt"), "é漢字ш", new UTF8Encoding(false));
        var its = Start(" & chcp 65001 >nul", readSize: 1);
        its.Write("type signs.txt\r");
        await Until(() => Said.Contains("é漢字ш"), Said);
        Assert.DoesNotContain('\uFFFD', Said);
    }

    [Fact]
    public async Task Closing_ends_what_was_started_in_it_and_what_that_started()
    {
        var its = Start();
        its.Write("cmd /d /c \"ping -n 600 127.0.0.1 >nul\"\r");
        await Until(() => its.Programs().Count >= 3, $"{its.Programs().Count}");
        Assert.True(its.HasMore);
        var all = its.Programs().Select(Process.GetProcessById).ToList();
        Assert.All(all, p => Assert.True(its.Has(p.Id)));
        await its.CloseAsync().WaitAsync(TimeSpan.FromSeconds(25));
        Assert.All(all, p => { Assert.True(p.WaitForExit(5000)); p.Dispose(); });
    }

    /// The browser for a sign-in, or an editor. On a PC of GitHub only, as it shows a window.
    [Fact]
    public async Task A_program_with_a_window_of_its_own_stays()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var its = Start();
        its.Write("start charmap.exe\r");
        List<Process> Maps() => [.. Process.GetProcessesByName("charmap")];
        await Until(() => Maps().Any(p => its.Has(p.Id)), Said);
        using var map = Maps().First(p => its.Has(p.Id));
        await its.CloseAsync().WaitAsync(TimeSpan.FromSeconds(25));
        await Task.Delay(500);
        Assert.False(map.HasExited);
        map.Kill();
        // It stands in the folder of the test.
        Assert.True(map.WaitForExit(5000));
    }

    [Fact]
    public async Task A_program_that_writes_fast_waits_until_it_is_shown()
    {
        var its = Start(draws: false);
        its.Write("for /l %i in (1,1,1000000) do @echo line %i of many that nobody reads\r");
        await Until(() => Said.Length >= PseudoTerminal.High, $"{Said.Length}");
        await Task.Delay(1500);
        var held = Said.Length;
        Assert.InRange(held, PseudoTerminal.High, PseudoTerminal.High + 16384);
        its.Acknowledge(held);
        await Until(() => Said.Length >= held + PseudoTerminal.High, $"{Said.Length}");
        // Paused again, and it can be closed all the same.
        await its.CloseAsync().WaitAsync(TimeSpan.FromSeconds(25));
    }

    [Fact]
    public void One_that_is_not_there_is_said()
    {
        Assert.Throws<GraftException>(() => PseudoTerminal.Start(new(Path.Combine(folder, "missing.exe")), 80, 25, _ => { }));
        Assert.Throws<ArgumentException>(() => PseudoTerminal.Start(new("cmd.exe"), 80, 25, _ => { }));
    }

    [Theory]
    [InlineData("plain")] [InlineData("")] [InlineData("two words")] [InlineData("a \"quote\" in it")] [InlineData(@"C:\ends with\")] [InlineData(@"C:\plain\")] [InlineData("\\\\\"")]
    public void A_word_arrives_as_it_was(string word)
    {
        var plan = new ProcessStartInfo(@"C:\Made up\tool.exe") { ArgumentList = { word, "next" } };
        Assert.Equal([@"C:\Made up\tool.exe", word, "next"], CommandLine.Parse(PseudoTerminal.Line(plan)));
    }

    [Fact]
    public void Text_to_paste_has_no_sign_that_could_be_a_command()
    {
        Assert.Equal("a[201~b\nc\td", TerminalText.Pasted("a\u001b[201~b\r\nc\td\u0007\u009b\r\n\n"));
        Assert.Equal((1, 3), (TerminalText.Lines("a"), TerminalText.Lines("a\nb\nc")));
        Assert.Equal("git status git log", TerminalText.OneLine(" git status\r\ngit log\u202e\n"));
        Assert.Equal("", TerminalText.Title("\u0007\r\n"));
        Assert.Equal(TerminalText.LongestTitle, TerminalText.Title(new('x', 500)).Length);
        // A sign of two parts is never cut in two.
        Assert.False(char.IsHighSurrogate(TerminalText.Title(new string('x', 58) + "😀😀😀")[^2]));
    }

    [Theory]
    [InlineData("https://example.com/a?b=c", true)] [InlineData("http://localhost:3000/", true)]
    [InlineData("file:///C:/Windows/notepad.exe", false)] [InlineData("javascript:alert(1)", false)] [InlineData("ms-settings:", false)] [InlineData("https://bank.example@other.example/", false)]
    [InlineData("https://example.com/\nmore", false)] [InlineData("example.com", false)] [InlineData("", false)]
    public void Only_the_address_of_a_web_page_is_a_link(string text, bool isOne) => Assert.Equal(isOne ? text : null, TerminalText.Link(text));

    [Fact]
    public void Saved_commands_come_back_and_never_send_themselves()
    {
        var list = new SavedCommands(folder);
        Assert.Empty(list.Load());
        SavedCommand one = new(Guid.NewGuid(), "Tests", "npm test"), two = new(Guid.NewGuid(), "", "git status");
        list.Save([one, two]);
        Assert.Equal([one, two], new SavedCommands(folder).Load());
        Assert.Throws<ArgumentException>(() => list.Save([one with { Text = "rm x\r" }]));
        Assert.Throws<GraftException>(() => list.Save([.. Enumerable.Range(0, SavedCommands.Most + 1).Select(_ => one with { Id = Guid.NewGuid() })]));
        // Somebody put a line break in the file. Nothing is taken from it, and it is never written over.
        var file = Path.Combine(folder, SavedCommands.FileName);
        var changed = File.ReadAllText(file).Replace("git status", "git status\\r");
        File.WriteAllText(file, changed);
        Assert.Throws<GraftException>(() => list.Load());
        Assert.Throws<GraftException>(() => list.Save([one]));
        Assert.Equal(changed, File.ReadAllText(file));
    }
}
