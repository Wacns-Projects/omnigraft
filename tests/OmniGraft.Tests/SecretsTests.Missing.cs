using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// "Nothing found" is only said when everything was read, for every app.
public sealed partial class SecretsTests
{
    public static TheoryData<Provider> Apps => [Provider.Claude, Provider.ChatGpt, Provider.Antigravity, Provider.Kimi, Provider.Grok];

    /// Where the app keeps its conversations, and the folder of the first one, or for Codex the one it is in.
    private (string All, string Its) PlacesOf(Provider app) => app switch
    {
        Provider.Claude => (Path.Combine(root, "projects"), Path.Combine(root, "projects", "shop", SessionId(1))),
        Provider.ChatGpt => (Path.Combine(root, "sessions"), Path.Combine(root, "sessions", "2030", "05", "14")),
        Provider.Antigravity => (Path.Combine(root, ".gemini", "antigravity-cli", "brain"), Path.Combine(root, ".gemini", "antigravity-cli", "brain", SessionId(1))),
        _ => (Path.Combine(root, "sessions"), SessionOf(1)),
    };

    private void Talk(Provider app, string says)
    {
        if (app == Provider.ChatGpt)
            Put(Line(new { timestamp = "2030-05-14T12:00:00Z", type = "session_meta", payload = new { id = SessionId(1), cwd = @"C:\work\shop" } }) + "\n"
                + Line(new { timestamp = "2030-05-14T12:00:00Z", type = "event_msg", payload = new { type = "user_message", message = says } }) + "\n", PlacesOf(app).Its, $"rollout-2030-05-14T12-00-00-{SessionId(1)}.jsonl");
        else if (app == Provider.Antigravity)
            Put(Line(new { step_index = 0, type = "USER_INPUT", created_at = "2030-05-14T12:00:00Z", content = says }) + "\n", PlacesOf(app).Its, ".system_generated", "logs", "transcript.jsonl");
        else Session(app, 1, "Shop", says);
    }

    /// While nobody may list the folder.
    private static void Closed(string folder, Action act)
    {
        Directory.CreateDirectory(folder);
        var (its, rights) = (new DirectoryInfo(folder), new DirectoryInfo(folder).GetAccessControl());
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        rights.AddAccessRule(rule);
        its.SetAccessControl(rights);
        try { act(); }
        finally { rights.RemoveAccessRule(rule); its.SetAccessControl(rights); }
    }

    [Theory]
    [MemberData(nameof(Apps))]
    public void Nothing_found_is_only_said_when_everything_was_read(Provider app)
    {
        Talk(app, "Hello");
        var (all, its) = PlacesOf(app);
        void Is(int exit, string said = "", bool isLink = false)
        {
            var (code, text) = Command(app: app);
            Assert.True(exit == code, $"{said}: {code}, {text}");
            Assert.Contains(exit == SecretsCommand.Found ? "1 key or password found" : "Nothing found", text);
            Assert.Equal(exit == SecretsCommand.Incomplete && !isLink, text.Contains("1 file or folder couldn't be read"));
            Assert.Equal(isLink, text.Contains("1 link to another folder wasn't followed."));
            using var read = JsonDocument.Parse(Command(json: true, app: app).Said);
            Assert.Equal((exit == SecretsCommand.Incomplete && !isLink ? 1 : 0, isLink ? 1 : 0), (read.RootElement.GetProperty("unread").GetInt32(), read.RootElement.TryGetProperty("linksNotFollowed", out var links) ? links.GetInt32() : 0));
        }
        Is(SecretsCommand.Clean, "all read");

        // Far up, and in the folder of the conversation.
        foreach (var folder in new[] { all, its })
        {
            Closed(Path.Combine(folder, "closed"), () => Is(SecretsCommand.Incomplete, "a closed folder"));
            Is(SecretsCommand.Clean, "open again");
            var link = Path.Combine(folder, "moved");
            Files.CreateJunction(link, Directory.CreateDirectory(Path.Combine(root, "elsewhere")).FullName);
            Is(SecretsCommand.Incomplete, "a link", isLink: true);
            Directory.Delete(link);
            // It is searched where it is.
            Files.CreateJunction(link, Directory.CreateDirectory(Path.Combine(all, "other")).FullName);
            Is(SecretsCommand.Clean, "a link to what is searched");
            Directory.Delete(link);
            var gone = Directory.CreateDirectory(Path.Combine(root, "gone")).FullName;
            Files.CreateJunction(link, gone);
            Directory.Delete(gone);
            Is(SecretsCommand.Incomplete, "a link to nothing", isLink: true);
            Directory.Delete(link);

            var file = Put("Hello", folder, "notes.md");
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) Is(SecretsCommand.Incomplete, "a file that is held");
            Is(SecretsCommand.Clean, "a file");
            File.WriteAllText(file, $"Use {Token}");
            Is(SecretsCommand.Found, "a file with a key");
            File.Delete(file);
        }

        // All of it is elsewhere, which is never followed in an account of its own.
        var moved = Path.Combine(root, "moved");
        Directory.Move(all, moved);
        Files.CreateJunction(all, moved);
        Is(SecretsCommand.Incomplete, "its own folder is a link", isLink: true);
        Directory.Delete(all);
    }

    [Theory]
    [MemberData(nameof(Apps))]
    public void An_account_is_searched_even_when_it_lists_no_conversation(Provider app)
    {
        Put($"Use {Token}", PlacesOf(app).All, "left", "output.log");
        var (exit, said) = Command(app: app);
        Assert.Equal(SecretsCommand.Found, exit);
        // There is nothing to open.
        Assert.DoesNotContain("omnigraft chat", said);
    }

    [Fact]
    public void Sessions_that_Grok_hides_are_searched_when_there_are_no_others()
    {
        Session(Provider.Grok, 1, "Shop", $"Use {Token}");
        Put(Line(new { hidden = true, num_messages = 2 }), SessionOf(1), "summary.json");
        var (exit, said) = Command(app: Provider.Grok);
        Assert.Equal(SecretsCommand.Found, exit);
        Assert.Contains("Grok (work), prompt", said);
    }

    [Fact]
    public void A_session_of_Kimi_without_the_file_about_it_is_read_whole()
    {
        Session(Provider.Kimi, 1, "Shop", $"Use {Token}");
        File.Delete(Path.Combine(SessionOf(1), "state.json"));
        Put(KimiSays($"I use {Xai}") + "\n", SessionOf(1), "agents", "agent-0", "wire.jsonl");
        Put($"many lines\n{Google}\n", SessionOf(1), "agents", "main", "tasks", "shell-1", "output.log");
        var (exit, said) = Command(app: Provider.Kimi);
        Assert.Equal(SecretsCommand.Found, exit);
        foreach (var kind in new[] { "3 keys and passwords found", "Kimi (work), prompt", "of a helper agent", "long output" }) Assert.Contains(kind, said);
    }

    [Theory]
    [InlineData(Provider.Claude, "tool-results", "a.txt")]
    [InlineData(Provider.Kimi, "agents", "main", "tasks", "shell-1", "output.log")]
    [InlineData(Provider.Grok, "terminal", "call-1.log")]
    public void Output_with_empty_bytes_is_text_too(Provider app, params string[] place)
    {
        Session(app, 1, "Shop", "Hello");
        var file = Put("", [PlacesOf(app).Its, .. place]);
        var (wide, both) = (Encoding.Unicode, Encoding.UTF8);
        foreach (var bytes in new byte[][]
        {
            both.GetBytes($"HOME=/c\0GITHUB_TOKEN={Token}\0PATH=/bin\0"), [.. wide.GetPreamble(), .. wide.GetBytes($"Use {Token} here\r\n")], [.. wide.GetBytes("Name  State\r\nUbuntu Running\r\n"), .. both.GetBytes($"KEY={Token}\n")],
            Encoding.BigEndianUnicode.GetBytes($"Use {Token} here"), [1, 0, 0, 7, .. both.GetBytes($" {Token} ")],
        })
        {
            File.WriteAllBytes(file, bytes);
            Assert.Equal(SecretsCommand.Found, Command(app: app).Exit);
        }
        // Known by its beginning, a picture isn't text and nothing that is missing.
        File.WriteAllBytes(file, [0x89, .. both.GetBytes($"PNG\r\n\u001a\n {Token} ")]);
        Assert.Equal(SecretsCommand.Clean, Command(app: app).Exit);
    }

    [Fact]
    public void A_log_that_is_still_written_is_read_as_far_as_it_is()
    {
        Session(Provider.Grok, 1, "Shop", "Hello");
        var file = Put("", SessionOf(1), "terminal", "call-1.log");
        using var writer = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(Encoding.UTF8.GetBytes($"Use {Token} here\n"));
        writer.Flush();
        Assert.Equal(SecretsCommand.Found, Command(app: Provider.Grok).Exit);
    }

    [Fact]
    public void A_conversation_of_Antigravity_without_a_record_counts_as_unread()
    {
        Directory.CreateDirectory(PlacesOf(Provider.Antigravity).Its);
        Assert.Equal(SecretsCommand.Incomplete, Command(app: Provider.Antigravity).Exit);
    }
}
