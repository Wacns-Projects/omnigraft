using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The same for the sessions of Kimi Code and Grok Build, made up after the shape their public source writes.
public sealed partial class SecretsTests
{
    private const long Noon = 1_900_000_000;
    private static string SessionId(int number) => $"0a1b2c3d-0000-4000-8000-{number:000000000000}";
    private Account HomeOf(Provider app) => app == Provider.Claude ? Home : new() { Provider = app, Name = "work", DataDir = root, HomeDir = root };
    private string SessionOf(int id) => Path.Combine(root, "sessions", "shop", SessionId(id));
    private static string Put(string text, params string[] path)
    {
        var file = Path.Combine(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private static string Kimi(string type, object what) => Line(new { type, time = Noon * 1000, message = type == "context.append_message" ? what : null, @event = type == "context.append_loop_event" ? what : null });
    private static string KimiAsks(object origin, params object[] content) => Kimi("context.append_message", new { role = "user", content, origin });
    private static string KimiSays(string text) => Kimi("context.append_loop_event", new { type = "content.part", part = new { type = "text", text } });
    private static object Part(string text, string? source = null) => new { type = "text", text, meta = source is null ? null : new { source } };
    private static readonly object OfPerson = new { kind = "user" };

    private static string Grok(string tag, object? content = null, object? its = null, object? raw = null, string? status = null) => JsonSerializer.Serialize(new
    {
        timestamp = Noon, method = "session/update", @params = new { update = new { sessionUpdate = tag, content, _meta = its, toolCallId = "call-1", title = "run", rawOutput = raw, status } },
    });
    private static string GrokSays(string text) => Grok("agent_message_chunk", new { type = "text", text });

    /// A conversation of this app with these prompts, as its list gives it.
    private void Session(Provider app, int id, string title, params string[] prompts)
    {
        if (app == Provider.Claude) File.AppendAllLines(Made(SessionId(id), "", prompts).File, [Line(new { type = "custom-title", customTitle = title, sessionId = SessionId(id) })]);
        else if (app == Provider.Kimi)
        {
            Put(Line(new { version = 2, title, createdAt = Noon * 1000, updatedAt = Noon * 1000, cwd = "C:/work/shop" }), SessionOf(id), "state.json");
            Put(string.Join('\n', prompts.Select(p => KimiAsks(OfPerson, Part(p)))) + "\n", SessionOf(id), "agents", "main", "wire.jsonl");
        }
        else
        {
            Put(Line(new { info = new { id = SessionId(id), cwd = @"C:\work\shop" }, generated_title = title, title_is_manual = true, num_messages = 4, last_active_at = "2030-05-14T12:00:00Z" }), SessionOf(id), "summary.json");
            Put(string.Join('\n', prompts.Select((p, i) => Grok("user_message_chunk", new { type = "text", text = p }, new { promptIndex = i }))) + "\n", SessionOf(id), "updates.jsonl");
        }
    }
    private (List<SecretHit> Hits, int Unread) LookIn(Provider app) => Look(ChatFiles.List(HomeOf(app), default).Chats, SecretMarks.New());
    private static string KindsOf(IEnumerable<SecretHit> hits) => string.Join(' ', hits.Select(h => h.Kind.Key).Order());

    [Theory]
    [InlineData(Provider.Claude)]
    [InlineData(Provider.Kimi)]
    [InlineData(Provider.Grok)]
    public void Each_promised_kind_is_found_in_the_conversations_of_the_app(Provider app)
    {
        var kinds = Kinds();
        for (var i = 0; i < Forms.Length; i++) Session(app, i, $"Form {i}", [.. kinds.Where(k => IsUsual(k.Kind, Forms[i].Form)).Select(k => Forms[i].Write(k.Name, k.Value))]);
        var (hits, unread) = LookIn(app);
        Assert.Equal(0, unread);
        for (var i = 0; i < Forms.Length; i++)
            Assert.Equal(string.Join(' ', kinds.Select(k => k.Kind).Where(k => IsUsual(k, Forms[i].Form)).Distinct().Order()), string.Join(' ', hits.Where(h => h.Chat.Id == SessionId(i)).Select(h => h.Kind.Key).Distinct().Order()));
        Assert.All(hits, AssertOpens);
    }

    // One of each kind, so that a find says where it was.
    private static readonly string Gitlab = "gl" + "pat-" + Lots(20), Npm = "np" + "m_" + Lots(36), Stripe = "sk" + "_live_" + Lots(24), Vercel = "vc" + "p_" + Lots(56), Google = "AI" + "za" + Lots(35), Xai = "xai" + "-" + Lots(80),
        Cloudflare = "cf" + "ut_" + Lots(48), Pypi = "pyp" + "i-" + Lots(150), Sentry = "sntry" + "u_" + Lots(64, Hex), Slack = "xox" + "b-" + $"{Lots(12, Digits)}-{Lots(12, Digits, "b")}-{Lots(24)}";

    [Fact]
    public void Of_Kimi_all_that_is_saved_with_a_session_is_looked_through()
    {
        Session(Provider.Kimi, 1, "Shop", "Hello");
        var main = Path.Combine(SessionOf(1), "agents", "main");
        File.AppendAllLines(Path.Combine(main, "wire.jsonl"),
        [
            KimiAsks(OfPerson, Part("Look at it"), Part($"The hook says {Token}", "user prompt submit hook")),
            KimiAsks(new { kind = "skill_activation", trigger = "user-slash", skillName = "ship" }, Part($"All about shipping with {Gitlab}", "skill activation")),
            Kimi("context.append_loop_event", new { type = "content.part", part = new { type = "think", think = $"It is {Npm}", hidden = true } }),
            Kimi("context.append_loop_event", new { type = "tool.result", toolCallId = "t1", result = new { output = $"It printed {Stripe}. The rest is in tasks/shell-result-0a1b2c3d/output.log" } }),
            KimiSays("Done"),
            Line(new { type = "context.undo", time = Noon * 1000, count = 1 }),
            Line(new { type = "context.apply_compaction", time = Noon * 1000, summary = $"It was {Vercel}" }),
        ]);
        Put($"many lines\n{Google}\n", main, "tasks", "shell-result-0a1b2c3d", "output.log");
        Put(KimiSays($"I use {Xai}") + "\n", SessionOf(1), "agents", "agent-0", "wire.jsonl");
        Put($"more\n{Cloudflare}\n", SessionOf(1), "agents", "agent-0", "tasks", "shell-result-0a1b2c3e", "output.log");
        Put(Line(new { note = $"plan with {Pypi}" }), SessionOf(1), "plan.json");
        // Pictures have no text.
        Put("GIF89a" + Sentry, main, "blobs", new string('a', 64));
        var (hits, unread) = LookIn(Provider.Kimi);
        Assert.Equal((0, "cloudflare github gitlab google npm pypi stripe vercel xai"), (unread, KindsOf(hits)));
        Assert.All(hits, AssertOpens);
        Assert.Equal("cloudflare xai", KindsOf(hits.Where(h => h.IsOfHelper)));
        Assert.All(hits, h => Assert.Equal("Shop", h.Title));
        Assert.Equal(("long output", ""), (hits.Single(h => h.Kind.Key == "google").Aside, hits.Single(h => h.Kind.Key == "stripe").Aside));
        Assert.StartsWith("It printed", ChatFiles.Step(hits[0].Of ?? hits[0].Chat, hits.Single(h => h.Kind.Key == "google").Place));
        Assert.All(hits.Where(h => h.Aside is not "long output" && h.Kind.Key != "pypi"), h => Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Noon), h.At));
        using (File.Open(Path.Combine(main, "tasks", "shell-result-0a1b2c3d", "output.log"), FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Equal(1, LookIn(Provider.Kimi).Unread);
    }

    [Fact]
    public void Of_Grok_all_that_is_saved_with_a_session_is_looked_through()
    {
        Session(Provider.Grok, 1, "Shop", "Hello");
        File.AppendAllLines(Path.Combine(SessionOf(1), "updates.jsonl"),
        [
            Grok("user_message_chunk", new { type = "text", text = $"<system-reminder>It is {Token}</system-reminder>" }, new { hideFromScrollback = true }),
            // Before it is over, a tool tells what came in so far.
            Grok("tool_call_update", new[] { new { type = "content", content = new { type = "text", text = $"now {Gitlab}" } } }, status: "in_progress"),
            Grok("tool_call_update", raw: new { type = "Bash", output = $"It printed {Npm}" }, status: "completed"),
        ]);
        Put($"many lines\n{Google}\n", SessionOf(1), "terminal", "call-1.log");
        Put($"# Before\n{Vercel}\n", SessionOf(1), "compaction", "segment_000.md");
        Put(Line(new { files = new Dictionary<string, string> { [".env"] = $"STRIPE={Stripe}" } }) + "\n", SessionOf(1), "rewind_points.jsonl");
        // A helper agent, one that this one started, and one whose conversation is gone.
        void Helper(int of, int id, string says)
        {
            Put(Line(new { child_session_id = SessionId(id), description = "Look", subagent_type = "explore" }), SessionOf(of), "subagents", SessionId(id), "meta.json");
            Session(Provider.Grok, id, "Look", says);
            Put(Line(new { info = new { cwd = @"C:\work\shop" }, session_kind = "subagent", num_messages = 2 }), SessionOf(id), "summary.json");
        }
        Helper(1, 2, $"Use {Xai}");
        Helper(2, 3, $"Use {Cloudflare}");
        Helper(9, 4, $"Use {Pypi}");
        var (hits, unread) = LookIn(Provider.Grok);
        Assert.Equal((0, "cloudflare github gitlab google npm pypi stripe vercel xai"), (unread, KindsOf(hits)));
        Assert.All(hits, AssertOpens);
        Assert.Equal("cloudflare pypi xai", KindsOf(hits.Where(h => h.IsOfHelper)));
        Assert.Equal([SessionId(1), SessionId(1), null], new[] { "xai", "cloudflare", "pypi" }.Select(k => hits.Single(h => h.Kind.Key == k).Of?.Id));
        Assert.Equal(("long output", ""), (hits.Single(h => h.Kind.Key == "google").Aside, hits.Single(h => h.Kind.Key == "npm").Aside));
    }

    [Fact]
    public void A_reply_of_Grok_that_was_saved_in_pieces_is_read_as_one()
    {
        Session(Provider.Grok, 1, "Shop", "Hello");
        var file = Path.Combine(SessionOf(1), "updates.jsonl");
        // News in between don't end it, and what comes after it isn't a part.
        File.AppendAllLines(file, [GrokSays("Take "), GrokSays(Token[..2]), Grok("plan"), GrokSays(Token[2..20]), GrokSays(Token[20..]), GrokSays(" for it, and DB_PASS"), GrokSays("WORD=" + Weak[..8]), GrokSays(Weak[8..]),
            Grok("agent_thought_chunk", new { type = "text", text = "0abc" }), Grok("tool_call"), GrokSays(Stripe)]);
        var (hits, unread) = LookIn(Provider.Grok);
        Assert.Equal((0, "github password stripe"), (unread, KindsOf(hits)));
        Assert.All(hits, h => Assert.Equal((StepKind.Reply, "", 1), (h.Step, h.Aside, h.Times)));
        Assert.Equal([Token[..2], "WORD=" + Weak[..8], Stripe], new[] { "github", "password", "stripe" }.Select(k => ChatFiles.Step(hits[0].Chat, hits.Single(h => h.Kind.Key == k).Place)));
        // The same key as when it is written at once.
        Session(Provider.Grok, 2, "Other", $"Use {Token}");
        Assert.Single(LookIn(Provider.Grok).Hits.Where(h => h.Kind.Key == "github").Select(h => h.Mark).Distinct());
    }

    [Fact]
    public void A_long_reply_in_thousands_of_pieces_is_read_whole()
    {
        Session(Provider.Grok, 1, "Shop", "Hello");
        File.AppendAllLines(Path.Combine(SessionOf(1), "updates.jsonl"), Enumerable.Range(0, 20000).Select(i => GrokSays(i % 10 == 0 ? $" a\\/b {Token} " : "word and more words ")));
        Assert.Equal(2000, Assert.Single(LookIn(Provider.Grok).Hits).Times);
    }

    [Fact]
    public void A_file_beside_a_session_can_have_any_name()
    {
        Session(Provider.Grok, 1, "Shop", "Hello");
        File.WriteAllText(Path.Combine(SessionOf(1), "notes.zst"), $"Use {Token}");
        var (hits, unread) = LookIn(Provider.Grok);
        Assert.Equal((0, "github"), (unread, KindsOf(hits)));
    }

    [Theory]
    [InlineData(Provider.Kimi, "Kimi")]
    [InlineData(Provider.Grok, "Grok")]
    public void The_command_names_the_app_and_the_conversation(Provider app, string name)
    {
        Session(app, 1, $"Use {Token} here", $"Use {Token}");
        var (exit, said) = Command(app: app);
        Assert.Equal(SecretsCommand.Found, exit);
        Assert.Contains($"{name} (work), prompt", said);
        Assert.Contains($"omnigraft chat {Providers.Key(app)} {SessionId(1)}", said);
        Assert.DoesNotContain("yet", said);
        AssertNoPiece(Token[4..], said, "command");
    }
}
