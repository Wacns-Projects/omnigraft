using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class TerminalLinkTests
{
    private static string? PromptIn(TerminalLink link) => link.Arguments.Skip(1).SingleOrDefault() is { } word
        ? Encoding.UTF8.GetString(Convert.FromBase64String(word["--prefill-b64=".Length..].Replace('-', '+').Replace('_', '/') is var its ? its.PadRight((its.Length + 3) / 4 * 4, '=') : "")) : null;

    [Theory]
    [InlineData("claude-cli://open", null, null, null)]
    [InlineData("claude-cli:open?q=hello+you%21", null, null, "hello you!")]
    [InlineData("CLAUDE-CLI://open/?q=%20a%0D%0Ab%20&q=c", null, null, "a\nb")]
    [InlineData(@"claude-cli://open?cwd=C:\made up\shop&q=%D9%85%20%26%20%25PATH%25%20%22x%22;y", @"C:\made up\shop", null, "م & %PATH% \"x\";y")]
    [InlineData("claude-cli://open?cwd=C%3A%5Cshop&repo=made/up#x", @"C:\shop", null, null)]
    [InlineData("claude-cli://open?repo=made-up/shop.app&q=", null, "made-up/shop.app", null)]
    [InlineData("claude-cli://install-plugin?plugin=made-up", null, null, "/plugin install made-up --marketplace anthropics/claude-plugins-official")]
    [InlineData("claude-cli://install-plugin?plugin=a.b&marketplace=made/up%23v1", null, null, "/plugin install a.b --marketplace made/up#v1")]
    [InlineData("claude-cli://install-plugin?plugin=a&marketplace=https://made.example/up.git", null, null, "/plugin install a --marketplace https://made.example/up.git")]
    public void What_a_link_asks_for_is_read_as_Claude_Code_reads_it(string link, string? folder, string? repo, string? prompt)
    {
        Assert.Equal(AppLinkKind.Unsure, AppLinks.KindOf(link));
        var its = TerminalLink.Read(link)!;
        Assert.Equal((folder, repo, prompt), (its.Folder, its.Repo, its.Prompt));
        // Without the first, Claude Code wouldn't warn of it.
        Assert.Equal("--deep-link-origin", its.Arguments[0]);
        Assert.Equal(prompt, PromptIn(its));
        Assert.All(its.Arguments, a => Assert.Matches(@"\A--[a-z0-9-]+(=[A-Za-z0-9_-]+)?\z", a));
    }

    [Theory]
    [InlineData("claude-cli://later?q=a")]
    [InlineData("claude-cli://Open")]
    [InlineData("claude-cli:///open")]
    [InlineData(@"claude-cli://open?cwd=\\server\share")]
    [InlineData("claude-cli://open?cwd=//server/share")]
    [InlineData(@"claude-cli://open?cwd=C:\a\..\b")]
    [InlineData("claude-cli://open?cwd=C:/a%E2%80%AEb")]
    [InlineData("claude-cli://open?cwd=C:/a%00b")]
    [InlineData("claude-cli://open?repo=made-up")]
    [InlineData("claude-cli://open?q=a%1Bb")]
    [InlineData("claude-cli://install-plugin")]
    [InlineData("claude-cli://install-plugin?plugin=-x")]
    [InlineData("claude-cli://install-plugin?plugin=a%20--b")]
    [InlineData("claude-cli://install-plugin?plugin=a&marketplace=a%20b/c")]
    [InlineData("claude-cli://install-plugin?plugin=a&marketplace=../b")]
    [InlineData("claude-cli://install-plugin?plugin=a&marketplace=b/c#v1")]
    public void What_Claude_Code_wouldnt_open_is_left_to_it(string link)
    {
        Assert.Null(TerminalLink.Read(link));
        Assert.Equal(AppLinkKind.Ordinary, AppLinks.KindOf(link));
    }

    [Fact]
    public void A_prompt_can_only_be_as_long_as_Claude_Code_takes_it()
    {
        Assert.Equal(5000, TerminalLink.Read("claude-cli://open?q=" + new string('a', 5000))!.Prompt!.Length);
        Assert.Null(TerminalLink.Read("claude-cli://open?q=" + new string('a', 5001)));
    }

    [Fact]
    public void A_repository_opens_where_the_account_last_worked_in_it_or_else_the_usual_one()
    {
        var root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            string Made(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            string File(string name, params string[] folders) { var file = Path.Combine(root, name); System.IO.File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { githubRepoPaths = new Dictionary<string, string[]> { ["made/up"] = folders } })); return file; }
            var (first, second) = (Made("first"), Made("second"));
            var own = File("own.json", Path.Combine(root, "gone"), first);
            var usual = File("usual.json", second);
            Assert.Equal(first, TerminalLink.FolderOf("Made/Up", own, usual));
            Assert.Equal(second, TerminalLink.FolderOf("made/up", File("none.json"), usual));
            Assert.Null(TerminalLink.FolderOf("made/other", own, usual));
            Assert.Null(TerminalLink.FolderOf("made/up", Path.Combine(root, "missing.json")));
        }
        finally { Directory.Delete(root, true); }
    }
}
