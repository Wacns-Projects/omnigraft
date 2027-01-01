using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What is kept of a reply beside its counts since 0.10, and that nobody loses counts by it.
public sealed class TokenDetailsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-details-" + Guid.NewGuid().ToString("N"));
    private readonly Account claude, codex;

    public TokenDetailsTests()
    {
        Account Made(Provider p) => new() { Provider = p, Name = "work", DataDir = Path.Combine(root, p + "-data"), HomeDir = Path.Combine(root, p + "-home") };
        (claude, codex) = (Made(Provider.Claude), Made(Provider.ChatGpt));
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private string Put(Account account, string name, params string[] lines)
    {
        var path = Path.Combine(account.HomeDir!, account.Provider == Provider.Claude ? @"projects\p" : "sessions", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Concat(lines.Select(l => l + "\n")));
        return path;
    }

    private static string At(double second) => new DateTime(2030, 5, 14, 10, 0, 0, DateTimeKind.Utc).AddSeconds(second).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
    private static string User(double second) => $$"""{"parentUuid":null,"type":"user","message":{"role":"user","content":"made up, with \"usage\" in it"},"timestamp":"{{At(second)}}"}""";
    private static string Part(string id, double second, string? tool = null, string branch = "main", string more = "") =>
        $$$$"""{"type":"assistant","gitBranch":"{{{{branch}}}}",{{{{more}}}}"timestamp":"{{{{At(second)}}}}","requestId":"r","message":{"id":"{{{{id}}}}","model":"claude-opus-5-6","content":[{{{{Content(tool)}}}}],"usage":{"input_tokens":10,"output_tokens":200}}}""";
    private static string Content(string? tool) => tool is null ? """{"type":"text","text":"made up"}""" : $$$"""{"type":"tool_use","name":"{{{tool}}}","input":{}}""";
    private static string Link(int number, double second) => $$"""{"type":"pr-link","sessionId":"a","prNumber":{{number}},"prUrl":"https://example.com/you/shop/pull/{{number}}","prRepository":"you/shop","timestamp":"{{At(second)}}"}""";

    private TokenLog Log => new(root);
    private string Index => Directory.GetFiles(Path.Combine(root, "tokens")).Single();

    /// The file as 0.9 writes it: all that stands before the mark of the details.
    internal static byte[] AsOf09(byte[] bytes) => bytes.AsSpan().LastIndexOf("MORE\u0001\0\0\0"u8) is >= 0 and var at ? bytes[..at] : bytes;

    /// Goes through a file the way 0.9 does, and says where it stops and how many replies it found.
    private static (long End, int Uses) ReadAs09(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Assert.Equal("OGTK"u8.ToArray(), reader.ReadBytes(4));
        Assert.Equal(1, reader.ReadInt32());
        reader.ReadInt64(); reader.ReadInt64();
        for (var words = reader.ReadInt32(); words > 0; words--) reader.ReadString();
        var found = 0;
        for (var files = reader.ReadInt32(); files > 0; files--)
        {
            reader.ReadString(); reader.ReadInt64(); reader.ReadInt64(); reader.ReadBoolean(); reader.ReadInt64(); reader.ReadUInt64(); reader.ReadInt32();
            for (var uses = reader.ReadInt32(); uses > 0; uses--, found++)
            {
                reader.ReadUInt64(); reader.ReadInt64(); reader.ReadInt32();
                for (var i = 0; i < 5; i++) reader.Read7BitEncodedInt64();
                reader.ReadByte();
            }
        }
        return (reader.BaseStream.Position, found);
    }

    [Fact]
    public void A_reply_of_Claude_says_its_tools_branch_and_time_over_all_its_parts()
    {
        Put(claude, "a.jsonl", User(0), Part("1", 3), Part("1", 5, "Read"), Part("1", 8, "Bash"), User(20), Part("2", 24, branch: "HEAD"), Part("3", 30));
        foreach (var uses in new[] { Log.Update(claude).Uses, Log.Saved(claude).Uses })
        {
            Assert.Equal(new UseDetails("", "main", "Read\nBash", 8000), uses[0].Details);
            Assert.Equal(new UseDetails("", "", "", 4000), uses[1].Details);
            Assert.Null(uses[0].Pull);
        }
    }

    [Fact]
    public void What_is_added_to_a_conversation_later_is_joined()
    {
        var path = Put(claude, "a.jsonl", User(0), Part("1", 3, "Read"));
        Log.Update(claude);
        File.AppendAllText(path, Part("1", 5, "Bash") + "\n" + User(10) + "\n" + Part("2", 12) + "\n" + Link(7, 13) + "\n");
        var uses = Log.Update(claude).Uses;
        Assert.Equal("Read\nBash", uses[0].Details!.Tools);
        // The end of it was read without its beginning, so it isn't guessed.
        Assert.Equal((3000, 2000), (uses[0].Details!.Took, uses[1].Details!.Took));
        Assert.All(uses, u => Assert.Equal("shop#7", u.Pull));
    }

    [Fact]
    public void A_helper_is_named_and_counted_for_the_pull_request_of_its_conversation()
    {
        Put(claude, "a.jsonl", User(0), Part("1", 3), Link(7, 10), User(11), Part("2", 13), Link(8, 20), User(21), Part("3", 25));
        Put(claude, @"a\subagents\agent-1.jsonl", User(4), Part("4", 5, more: "\"attributionAgent\":\"Explore\",\"isSidechain\":true,"));
        Put(claude, @"a\subagents\agent-2.jsonl", User(14), Part("5", 15));
        var uses = Log.Update(claude).Uses;
        Assert.Equal([("", "shop#7"), ("Explore", "shop#7"), ("", "shop#8"), (UseDetails.Nameless, "shop#8"), ("", "shop#8")], uses.Select(u => (u.Details!.Helper!, u.Pull!)));
    }

    [Fact]
    public void Codex_says_the_time_only_where_each_reply_has_a_record_of_its_own()
    {
        string Line(double second, string type, string payload) => $$"""{"timestamp":"{{At(second)}}","type":"{{type}}","payload":{{payload}}}""";
        const string counts = """{"input_tokens":100,"cached_input_tokens":0,"output_tokens":50}""";
        Put(codex, "rollout-1.jsonl", Line(0, "session_meta", """{"cwd":"C:\\work\\shop","git":{"branch":"fix"},"source":{"subagent":{"thread_spawn":{"agent_path":"/root/tests"}}}}"""),
            Line(1, "turn_context", """{"model":"gpt-6-sol"}"""), Line(2, "response_item", """{"type":"function_call","name":"exec_command"}"""),
            Line(4, "token_usage_record", $$"""{"response_id":"1","model":"gpt-6-sol","usage":{{counts}}}"""), Line(9, "response_item", """{"type":"function_call_output","output":"made up"}"""),
            Line(12, "token_usage_record", $$"""{"response_id":"2","model":"gpt-6-sol","usage":{{counts}}}"""));
        Put(codex, "rollout-2.jsonl", Line(20, "session_meta", """{"cwd":"C:\\work\\shop"}"""), Line(21, "turn_context", """{"model":"gpt-6-sol"}"""), Line(22, "response_item", """{"type":"custom_tool_call","name":"apply_patch"}"""),
            Line(23, "response_item", """{"type":"custom_tool_call_output","output":"made up"}"""), Line(24, "event_msg", $$$"""{"type":"token_count","info":{"total_token_usage":{{{counts}}}}}"""));
        Assert.Equal([new("tests", "fix", "exec_command", 3000), new("tests", "fix", "", 3000), new("", null, "apply_patch", null)], Log.Update(codex).Uses.Select(u => u.Details!));
    }

    [Fact]
    public void An_index_of_09_whose_record_is_gone_keeps_its_uses()
    {
        var (gone, stays) = (Put(claude, "a.jsonl", User(0), Part("1", 3)), Put(claude, "b.jsonl", User(10), Part("2", 13, "Read")));
        Log.Update(claude);
        File.WriteAllBytes(Index, AsOf09(File.ReadAllBytes(Index)));
        File.Delete(gone);
        Assert.Equal(2, Log.Saved(claude).Uses.Count);
        for (var again = 0; again < 2; again++)
        {
            var uses = Log.Update(claude).Uses;
            Assert.Equal((2, 200L, 200L), (uses.Count, uses[0].Output, uses[1].Output));
            // Its name says that it is no helper's. Nothing else is known of it.
            Assert.Equal((new("", null, null, null), new("", "main", "Read", 3000)), (uses[0].Details!, uses[1].Details!));
        }
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "tokens"), "*.damaged"));
        Assert.True(File.Exists(stays));
    }

    [Fact]
    public void Version_09_reads_the_file_and_what_it_writes_is_good_here()
    {
        Put(claude, "a.jsonl", User(0), Part("1", 3), User(5), Part("2", 8), Link(7, 9));
        Log.Update(claude);
        var whole = File.ReadAllBytes(Index);
        var old = AsOf09(whole);
        Assert.True(old.Length < whole.Length);
        // It stops before the details and never looks at them.
        Assert.Equal((old.Length, 2), ReadAs09(whole));
        // It leaves them out when it writes. They are read again.
        File.WriteAllBytes(Index, old);
        Assert.All(Log.Update(claude).Uses, u => Assert.Equal((3000, "shop#7"), (u.Details!.Took, u.Pull)));
    }

    [Theory, InlineData(1), InlineData(9), InlineData(25)]
    public void Damaged_details_cost_no_counts(int missing)
    {
        var path = Put(claude, "a.jsonl", User(0), Part("1", 3));
        Log.Update(claude);
        File.WriteAllBytes(Index, File.ReadAllBytes(Index)[..^missing]);
        File.Delete(path);
        Assert.Equal(200, Assert.Single(Log.Update(claude).Uses).Output);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "tokens"), "*.damaged"));
    }

    [Fact]
    public void Nothing_that_was_said_is_kept()
    {
        Put(claude, "a.jsonl", User(0), Part("1", 3, "Read"), Link(7, 9));
        Log.Update(claude);
        var kept = Encoding.UTF8.GetString(File.ReadAllBytes(Index));
        Assert.DoesNotContain("made up", kept);
        Assert.DoesNotContain("example.com", kept);
    }
}
