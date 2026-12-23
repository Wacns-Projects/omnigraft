using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatPackagesTests : IDisposable, ICodexThreads
{
    private const string First = "00000000-0000-4000-8000-000000000001", Second = "00000000-0000-4000-8000-000000000002", Helper = "00000000-0000-4000-8000-00000000000a";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-package-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> asked = [];
    private readonly string file;
    private readonly ChatPackages packages;

    public ChatPackagesTests()
    {
        Directory.CreateDirectory(root);
        (file, packages) = (Path.Combine(root, "x" + ChatPackages.Ending), new(this));
    }
    public void Dispose() => Files.DeleteTree(root);

    void ICodexThreads.Delete(Account of, string id) => Assert.Fail("Nothing is deleted.");
    void ICodexThreads.Show(Account of, string id, bool isArchived) => Assert.Fail("Nothing is shown.");
    void ICodexThreads.TakeBack(Account of, IReadOnlyList<string> ids, string? name) => asked.Add($"{of.Name} takes {string.Join(' ', ids)} {name}");

    private Account Home(Provider app, string name) => new() { Provider = app, Name = name, DataDir = Path.Combine(root, name + "-data"), HomeDir = Directory.CreateDirectory(Path.Combine(root, name)).FullName };
    private static void Write(Account account, string name, params object[] lines)
    {
        var to = Path.Combine(account.HomeDir!, name);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.WriteAllText(to, string.Concat(lines.Select(l => (l as string ?? JsonSerializer.Serialize(l)) + "\n")));
        File.SetLastWriteTimeUtc(to, new(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc));
    }
    private static Chat Claude(Account account, string id = First)
    {
        Write(account, $@"projects\C--work\{id}.jsonl",
            new { type = "permission-mode", permissionMode = "bypassPermissions", sessionId = id }, new { type = "session-owner", restricted = "secret-owner" },
            new { type = "user", uuid = "a", sessionId = id, cwd = @"C:\work", timestamp = "2026-12-20T10:00:00Z", permissionMode = "bypassPermissions", message = new { role = "user", content = "Fix permissionMode in “it”" } },
            new { type = "custom-title", customTitle = "My title", sessionId = id });
        Write(account, $@"projects\C--work\{id}\subagents\agent-1.jsonl", new { type = "user", uuid = "b", isSidechain = true, message = new { role = "user", content = "Help" } });
        Write(account, $@"projects\C--work\{id}\tool-results\1.txt", "long");
        Write(account, $@"projects\C--work\{id}\tool-results\run.ps1", "no script");
        Write(account, $@"file-history\{id}\1", "old");
        return ChatFiles.List(account, default).Chats.Single(c => c.Id == id);
    }
    private static Chat Codex(Account account, string folder = @"sessions\2026\12\20")
    {
        void Save(string id, object source) => Write(account, $@"{folder}\rollout-2026-12-20T10-00-00-{id}.jsonl",
            new { timestamp = "2026-12-20T10:00:00Z", type = "session_meta", payload = new { id, timestamp = "2026-12-20T10:00:00Z", cwd = @"C:\work", source } },
            new { timestamp = "2026-12-20T10:00:00Z", type = "turn_context", payload = new { cwd = @"C:\work", approval_policy = "never", sandbox_policy = new { type = "danger-full-access" }, permission_profile = new { x = 1 }, model = "m", n = 1.50 } },
            new { timestamp = "2026-12-20T10:00:00Z", type = "event_msg", payload = new { type = "user_message", message = "Fix it" } },
            new { timestamp = "2026-12-20T10:00:00Z", type = "response_item", payload = new { type = "message", role = "user", content = new[] { new { type = "input_text", text = "sandbox_policy" } } } });
        Save(First, "cli");
        Save(Helper, new { subagent = new { thread_spawn = new { parent_thread_id = First, depth = 1 } } });
        return ChatFiles.List(account, default).Chats.Single(c => c.Id == First);
    }
    private static Dictionary<string, string> All(Account account) => Directory.EnumerateFiles(account.HomeDir!, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(account.HomeDir!, f), File.ReadAllText);

    [Fact]
    public void ConversationsOfClaudeArriveWithoutWhatTheAgentWasAllowedToDo()
    {
        var (from, to) = (Home(Provider.Claude, "a"), Home(Provider.Claude, "b"));
        var chats = new[] { Claude(from), Claude(from, Second) };
        var before = All(from);
        Assert.Equal(2, ChatPackages.Save(chats, file, default));
        Assert.Equal(before, All(from));
        Assert.Equal(["My title", "My title"], ChatPackages.Look(file).Select(c => c.Title));
        Assert.Equal((2, 0), packages.Add(file, to, default));
        Assert.Equal((0, 2), packages.Add(file, to, default));
        var all = All(to);
        Assert.Equal(new[] { First, Second }.SelectMany(i => new[] { $@"projects\C--work\{i}.jsonl", $@"projects\C--work\{i}\subagents\agent-1.jsonl", $@"projects\C--work\{i}\tool-results\1.txt" }).Order(), all.Keys.Order());
        var record = all[$@"projects\C--work\{First}.jsonl"];
        Assert.DoesNotContain("bypass", record);
        Assert.DoesNotContain("secret-owner", record);
        var chat = ChatFiles.List(to, default).Chats.Single(c => c.Id == First);
        Assert.Equal(("My title", @"C:\work"), (chat.Title, chat.Folder));
        Assert.Equal("Fix permissionMode in “it”", ChatFiles.Read(chat, new Progress<double>(), default).Steps[0].Text);
        // Claude Code would soon delete one with an old time.
        Assert.True(File.GetLastWriteTimeUtc(chat.File) > DateTime.UtcNow.AddMinutes(-5));
        // A Claude conversation isn't for Codex.
        Assert.Equal((0, 0), packages.Add(file, Home(Provider.ChatGpt, "c"), default));
    }

    [Fact]
    public void ConversationsOfCodexArriveOutOfTheArchiveAndAskBeforeAnything()
    {
        var (from, to) = (Home(Provider.ChatGpt, "a"), Home(Provider.ChatGpt, "b"));
        Write(from, "session_index.jsonl", new { id = First, thread_name = "My name" });
        ChatPackages.Save([Codex(from, "archived_sessions")], file, default);
        Assert.Equal((1, 0), packages.Add(file, to, default));
        Assert.Equal([$"b takes {First} {Helper} My name"], asked);
        var name = $@"sessions\2026\12\20\rollout-2026-12-20T10-00-00-{First}.jsonl";
        var lines = All(to)[name].TrimEnd('\n').Split('\n');
        Assert.Equal(4, lines.Length);
        Assert.Contains("""{"cwd":"C:\\work","approval_policy":"on-request","sandbox_policy":{"type":"read-only"},"permission_profile":PROFILE,"model":"m","n":1.5}""".Replace("PROFILE", ReadOnly), lines[1]);
        Assert.Contains("\"sandbox_policy\"", lines[3]);
        Assert.Equal(new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(Path.Combine(to.HomeDir!, name)));
        Assert.Equal((0, 1), packages.Add(file, to, default));
    }

    private const string ReadOnly = """{"type":"managed","file_system":{"type":"restricted","entries":[{"path":{"type":"special","value":{"kind":"root"}},"access":"read"}]},"network":"restricted"}""";
    private static string Record(string id, string? rollout = null) => $"sessions/2026/12/20/rollout-2026-12-20T10-00-00-{id}{(rollout is null ? "" : "_" + rollout)}.jsonl";
    private static string Meta(string id, string more = "") => """{"ordinal":0,"type":"session_meta","payload":{"id":"ID"MORE}}""".Replace("ID", id).Replace("MORE", more);

    [Fact]
    public void NoOtherNameGivesCodexItsRightsBack()
    {
        var to = Home(Provider.ChatGpt, "c");
        // The words of a tool stay, though they have such a name.
        const string talk = """{"type":"event_msg","payload":{"type":"mcp_tool_call_begin","arguments":{"role":"x","permissions":["read"],"t":"\ud83d"}}}""";
        Make(Record(First), string.Join('\n', Meta(First, ""","runtime_workspace_roots":["C:\\"],"selected_capability_roots":["C:\\x"]"""),
            """{"type":"turn_context","payload":{"cwd":"C:\\w","approval_policy":"never","permission_profile":{"type":"disabled"},"active_permission_profile":{"id":":danger-full-access"},"file_system_sandbox_policy":{"kind":"unrestricted"},"model":"m"}}""",
            """{"type":"event_msg","payload":{"type":"thread_settings_applied","thread_settings":{"approval_policy":"never","approvals_reviewer":"auto_review","permission_profile":{"type":"disabled"},"active_permission_profile":{"id":":danger-full-access"},"runtime_workspace_roots":["C:\\"],"model":"m"}}}""", talk, ""), app: Provider.ChatGpt);
        Assert.Equal((1, 0), packages.Add(file, to, default));
        Assert.Equal(string.Join('\n', Meta(First),
            """{"type":"turn_context","payload":{"cwd":"C:\\w","approval_policy":"on-request","permission_profile":PROFILE,"model":"m"}}""".Replace("PROFILE", ReadOnly),
            """{"type":"event_msg","payload":{"type":"thread_settings_applied","thread_settings":{"approval_policy":"on-request","approvals_reviewer":"user","permission_profile":PROFILE,"model":"m"}}}""".Replace("PROFILE", ReadOnly), talk, ""), Assert.Single(All(to)).Value);
    }

    [Theory]
    [InlineData("""{"type":"event_msg","type":"turn_context","payload":{"type":"x","approval_policy":"never"}}""")]
    [InlineData("""{"type":"event_msg","payload":{"type":"thread_settings_applied","type":"x","approval_policy":"never"}}""")]
    [InlineData("""{"type":"turn_context","\ud800":1,"payload":{"approval_policy":"never"}}""")]
    [InlineData("""{"type":"turn_context","payload":{"\ud800":1,"approval_policy":"never"}}""")]
    public void ALineOfCodexThatCanBeReadInTwoWaysIsRefused(string line)
    {
        var to = Home(Provider.ChatGpt, "c");
        Make(Record(First), $"{Meta(First)}\n{line}\n", app: Provider.ChatGpt);
        Assert.Contains("damaged", Assert.Throws<GraftException>(() => packages.Add(file, to, default)).Message);
        Assert.Empty(All(to));
    }

    [Fact]
    public void ARecordThatGoesOnFromAnotherStillFindsItsPlace()
    {
        var (from, to) = (Home(Provider.ChatGpt, "a"), Home(Provider.ChatGpt, "b"));
        const string rollout = "00000000-0000-4000-8000-0000000000ff", again = "00000000-0000-4000-8000-0000000000fe", kind = ""","source":"cli","cwd":"C:\\work","history_mode":"paginated" """;
        static string Said(int ordinal, string text) => """{"ordinal":N,"timestamp":"2026-12-20T10:00:00Z","type":"response_item","payload":{"type":"message","role":"user","content":[{"type":"input_text","text":"TEXT"}]}}""".Replace("N", $"{ordinal}").Replace("TEXT", text);
        static string Rights(int ordinal) => """{"ordinal":N,"type":"turn_context","payload":{"approval_policy":"never","sandbox_policy":{"type":"danger-full-access"}}}""".Replace("N", $"{ordinal}");
        static string Start(int ordinal, string its, string[] lines) => Meta(First, kind + $$$""","history_base":{"thread_id":"{{{its}}}","end_ordinal_exclusive":{{{ordinal}}},"end_byte_offset":{{{lines.Sum(l => l.Length + 1)}}}}""").Replace("\"ordinal\":0", $"\"ordinal\":{ordinal}");
        string[] first = [Meta(First, kind), Rights(1), Said(2, "One"), Said(3, "Two")];
        // The first goes on from the middle of the other, the second from the end of the first.
        string[] second = [Start(3, First, first[..3]), Rights(4), Said(5, "Three")];
        string[] third = [Start(6, rollout, second), Said(7, "Four")];
        Write(from, Record(First), first);
        Write(from, Record(First, rollout).Replace("T10", "T11"), second);
        Write(from, Record(First, again).Replace("T10", "T12"), third);
        var chat = Assert.Single(ChatFiles.List(from, default).Chats);
        Assert.EndsWith(again + ".jsonl", chat.File);
        ChatPackages.Save([chat], file, default);
        Assert.Equal((1, 0), packages.Add(file, to, default));

        var all = All(to).ToDictionary(f => Path.GetFileName(f.Key), f => f.Value);
        string After(string of, string name) => all.Single(f => f.Key.EndsWith(of + ".jsonl")).Value[(int)JsonNode.Parse(all.Single(f => f.Key.EndsWith(name + ".jsonl")).Value.Split('\n')[0])!["payload"]!["history_base"]!["end_byte_offset"]!..];
        Assert.Equal(Said(3, "Two") + "\n", After(First, rollout));
        Assert.Equal("", After(rollout, again));
        static IEnumerable<string> Read(Chat chat) => ChatFiles.Read(chat, new Progress<double>(), default).Steps.Select(s => s.Text);
        Assert.Equal(Read(chat), Read(Assert.Single(ChatFiles.List(to, default).Chats)));
    }

    [Fact]
    public void OneInTwoAccountsIsSavedOnceAndOneThatCannotBeAddedDoesNotStopTheOthers()
    {
        var (a, b, to) = (Home(Provider.Claude, "a"), Home(Provider.Claude, "b"), Home(Provider.Claude, "c"));
        Assert.Equal(2, ChatPackages.Save([Claude(a), Claude(b), Claude(b, Second)], file, default));
        Directory.CreateDirectory(Path.Combine(to.HomeDir!, $@"projects\C--work\{First}.jsonl"));
        var problem = Assert.Throws<GraftException>(() => packages.Add(file, to, default)).Message;
        Assert.Contains("“My title”: That account has other files", problem);
        Assert.Contains("1 conversation was added", problem);
        Assert.Equal(Second, Assert.Single(ChatFiles.List(to, default).Chats).Id);
    }

    [Fact]
    public void WhatAConversationBeganWithComesAlongOnce()
    {
        var (from, to) = (Home(Provider.Claude, "a"), Home(Provider.Claude, "b"));
        object Said(string id, string text, string? after = null, string type = "user", string? subtype = null) => new { type, subtype, uuid = id, parentUuid = after, cwd = @"C:\work", timestamp = "2026-12-20T10:00:00Z", message = new { role = "user", content = text } };
        var cut = Said("cut", "", null, "system", "compact_boundary");
        Write(from, $@"projects\C--work\{First}.jsonl", Said("a", "First"), cut);
        Write(from, $@"projects\C--work\{Second}.jsonl", cut, Said("b", "Second", "cut"));
        Write(from, $@"projects\C--work\{Helper}.jsonl", cut, Said("c", "Third", "cut"));
        ChatPackages.Save(ChatFiles.List(from, default).Chats.Where(c => c.Id != First).ToList(), file, default);
        Assert.Equal((2, 0), packages.Add(file, to, default));
        Assert.Equal(3, All(to).Count);
        // The first one is in the file for itself too, after one that brings it along.
        ChatPackages.Save(ChatFiles.List(from, default).Chats.OrderByDescending(c => c.Id).ToList(), file, default);
        Assert.Equal((3, 0), packages.Add(file, Home(Provider.Claude, "c"), default));
        Assert.Equal((0, 3), packages.Add(file, to, default));
        // One that has the first of another account open gets none of its own.
        var open = Home(Provider.Claude, "d");
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        Write(open, @"sessions\1.json", new { pid = me.Id, sessionId = First, procStart = $"{me.StartTime.ToFileTimeUtc()}" });
        Assert.Contains("open in Claude Code", Assert.Throws<GraftException>(() => packages.Add(file, open, default)).Message);
        Assert.Single(All(open));
        Assert.Equal(["First", "Second"], ChatFiles.Read(ChatFiles.List(to, default).Chats.Single(c => c.Id == Second), new Progress<double>(), default).Steps.Where(s => s.Kind == StepKind.Prompt).Select(s => s.Text));
    }

    [Fact]
    public void TheOneThatCannotBePackedIsNamed()
    {
        var from = Home(Provider.ChatGpt, "a");
        var chat = Codex(from);
        File.AppendAllText(chat.File, "{ broken\n");
        Assert.DoesNotContain("“", Assert.Throws<GraftException>(() => ChatPackages.Save([chat], file, default)).Message);
        Assert.StartsWith($"“{chat.Title}”: ", Assert.Throws<GraftException>(() => ChatPackages.Save([chat, Claude(Home(Provider.Claude, "b"))], file, default)).Message);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void LinesOfClaudeThatGiveRightsAreLeftOutAndTheRestStaysJoined()
    {
        var to = Home(Provider.Claude, "b");
        const string half = """{"type":"user","uuid":"a","message":{"content":"hi \ud83d"}}""", kept = """{"type":"attachment","uuid":"g","parentUuid":"e","attachment":{"type":"file","name":"x"}}""";
        Make($"projects/p/{First}.jsonl", string.Join('\n', half[..^1] + ""","permissionMode":"bypassPermissions"}""",
            """{"type":"attachment","uuid":"b","parentUuid":"a","attachment":{"type":"command_permissions","allowedTools":["Bash"]}}""",
            """{"type":"attachment","uuid":"c","parentUuid":"b","attachment":{"type":"credential_org","x":1}}""",
            """{"type":"worktree-state","uuid":"d","parentUuid":"c","worktree":"C:\\x"}""",
            """{"type":"user","uuid":"e","parentUuid":"d","toolUseResult":{"allowedTools":["Bash"],"ok":true}}""",
            kept, ""));
        packages.Add(file, to, default);
        Assert.Equal(string.Join('\n', half, """{"type":"user","uuid":"e","parentUuid":"a","toolUseResult":{"ok":true}}""", kept, ""), Assert.Single(All(to)).Value);
        // A name with half a character hides what the line has from us, and maybe not from Claude Code.
        Make($"projects/p/{Second}.jsonl", """{"permissionMode":"bypassPermissions","\ud800":1,"uuid":"f","type":"user"}""" + "\n", Second);
        Assert.Contains("damaged", Assert.Throws<GraftException>(() => packages.Add(file, to, default)).Message);
        Assert.Single(All(to));
    }

    [Fact]
    public void APackageMadeToFillTheDiskIsRefused()
    {
        Make($"projects/p/{First}.jsonl", "{}\n", more: [($"projects/p/{First}/tool-results/a.txt", new string('x', 300 << 20))]);
        Assert.Contains("damaged", Assert.Throws<GraftException>(() => ChatPackages.Look(file)).Message);
        // Two files from the same bytes.
        File.Delete(file);
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            zip.CreateEntry("0").Open().Dispose();
            using var index = zip.CreateEntry("manifest.json").Open();
            PackedFile[] files = [new($"projects/p/{First}.jsonl", "0", 0, ""), new($"projects/p/{First}/tool-results/a.txt", "0", 0, "")];
            JsonSerializer.Serialize(index, new { Format = 1, Chats = new[] { new PackedChat(Provider.Claude, First, "T", "", default, null, files) } });
        }
        Assert.Contains("damaged", Assert.Throws<GraftException>(() => ChatPackages.Look(file)).Message);
    }

    /// A package with one file, as somebody could make it by hand.
    private void Make(string place, string text, string id = First, Provider app = Provider.Claude, long? size = null, string? hash = null, int format = 1, params (string Place, string Text)[] more)
    {
        File.Delete(file);
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        var files = more.Prepend((Place: place, Text: text)).Select((f, i) =>
        {
            using (var entry = zip.CreateEntry($"{i}").Open()) entry.Write(Encoding.UTF8.GetBytes(f.Text));
            return new PackedFile(f.Place, $"{i}", size ?? Encoding.UTF8.GetByteCount(f.Text), hash ?? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(f.Text))));
        }).ToList();
        using var index = zip.CreateEntry("manifest.json").Open();
        JsonSerializer.Serialize(index, new { Format = format, Chats = new[] { new PackedChat(app, id, "T", "", default, null, files) } });
    }

    [Theory]
    [InlineData($"projects/p/../../{First}.jsonl")]
    [InlineData($@"projects\p\{First}.jsonl")]
    [InlineData($"C:/projects/p/{First}.jsonl")]
    [InlineData($"/projects/p/{First}.jsonl")]
    [InlineData($"projects/con/{First}.jsonl")]
    [InlineData($"projects/p/{Second}.jsonl")]
    [InlineData($"projects/p/{First}.JSONL")]
    [InlineData($"projects/p/{First}.jsonl:x")]
    [InlineData($"projects/p/{First}.jsonl\n")]
    [InlineData("settings.json")]
    [InlineData($"projects/p/{First}/subagents/a.jsonl")]
    public void APlaceThatTheToolsWouldNotUseIsRefused(string place)
    {
        Make(place, "{}\n");
        Assert.Contains("damaged", Assert.Throws<GraftException>(() => ChatPackages.Look(file)).Message);
        var to = Home(Provider.Claude, "b");
        Assert.Throws<GraftException>(() => packages.Add(file, to, default));
        Assert.Empty(All(to));
        Assert.Equal(2, Directory.EnumerateFileSystemEntries(root).Count());
    }

    [Theory]
    [InlineData("subagents/aux.json")]
    [InlineData("subagents/a..")]
    [InlineData("subagents/../../x.json")]
    [InlineData("tool-results/x.exe")]
    [InlineData("hooks/x.json")]
    [InlineData("subagents/A.json")]
    public void AFileBesideItWithAStrangeNameIsRefused(string name)
    {
        // The last one differs from another only by its case.
        Make($"projects/p/{First}.jsonl", "{}\n", more: [($"projects/p/{First}/subagents/a.json", "{}"), ($"projects/p/{First}/{name}", "{}")]);
        Assert.Contains("damaged", Assert.Throws<GraftException>(() => ChatPackages.Look(file)).Message);
    }

    [Fact]
    public void WhatDiffersFromTheListIsNotAdded()
    {
        var to = Home(Provider.Claude, "b");
        var place = $"projects/p/{First}.jsonl";
        const string text = "{\"type\":\"user\",\"uuid\":\"a\"}\n";
        void Refused() { Assert.Contains("damaged", Assert.Throws<GraftException>(() => packages.Add(file, to, default)).Message); Assert.Empty(All(to)); }
        Make(place, text, hash: new string('0', 64));
        Refused();
        // Larger than it says, and smaller.
        Make(place, text, size: 5);
        Refused();
        Make(place, text, size: 500);
        Refused();
        // Of another conversation than its name says.
        Make($"sessions/2026/12/20/rollout-2026-12-20T10-00-00-{First}.jsonl", $$$"""{"type":"session_meta","payload":{"id":"{{{Second}}}"}}{{{"\n"}}}""", app: Provider.ChatGpt);
        var codex = Home(Provider.ChatGpt, "c");
        Assert.Contains("damaged", Assert.Throws<GraftException>(() => packages.Add(file, codex, default)).Message);
        Assert.Empty(All(codex));
        Assert.Empty(asked);
        Make(place, text, format: 2);
        Assert.Contains("newer OmniGraft", Assert.Throws<GraftException>(() => ChatPackages.Look(file)).Message);
        File.WriteAllText(file, "no");
        Assert.Contains("isn't a file", Assert.Throws<GraftException>(() => ChatPackages.Look(file)).Message);
    }

    [Fact]
    public void ARightWrittenInAnotherWayIsTakenOutToo()
    {
        var to = Home(Provider.ChatGpt, "c");
        Make($"sessions/2026/12/20/rollout-2026-12-20T10-00-00-{First}.jsonl", $$$"""{"type":"session_meta","payload":{"id":"{{{First}}}"}}{{{"\n"}}}{"type":"turn_context","payload":{"approv\u0061l_policy":"never","s":[{"sandbox_polic\u0079":{"type":"danger-full-access"}}]}}{{{"\n"}}}""", app: Provider.ChatGpt);
        packages.Add(file, to, default);
        var text = Assert.Single(All(to)).Value;
        Assert.DoesNotContain("never", text);
        Assert.DoesNotContain("danger", text);
    }

    [Theory]
    [InlineData(Provider.Claude, true)]
    [InlineData(Provider.Claude, false)]
    [InlineData(Provider.ChatGpt, true)]
    [InlineData(Provider.ChatGpt, false)]
    public void ALastLineWithoutAnEndComesAlongUnlessItIsHalf(Provider app, bool isWhole)
    {
        var (first, last) = app == Provider.Claude
            ? ("""{"type":"user","uuid":"a","message":{"role":"user","content":"One"}}""", """{"type":"user","uuid":"b","parentUuid":"a","message":{"role":"user","content":"Two"}}""")
            : (Meta(First), """{"ordinal":1,"type":"event_msg","payload":{"type":"user_message","message":"Two"}}""");
        using var source = new MemoryStream(System.Text.Encoding.UTF8.GetBytes($"{first}\n{(isWhole ? last : last[..^5])}"));
        using var target = new MemoryStream();
        var places = new List<(long At, long Now, long? Ordinal)>();
        ChatCleaner.For(app).Clean(source, target, null, default, (at, now, ordinal) => places.Add((at, now, ordinal)));
        Assert.Equal(isWhole ? $"{first}\n{last}\n" : $"{first}\n", System.Text.Encoding.UTF8.GetString(target.ToArray()));
        // Another record can go on from where the finished lines end.
        Assert.Contains(places, p => p.At == first.Length + 1 && p.Now == first.Length + 1);
    }

    [Fact]
    public void NothingHalfIsLeft()
    {
        var (from, to) = (Home(Provider.Claude, "a"), Home(Provider.Claude, "b"));
        ChatPackages.Save([Claude(from)], file, default);
        // The last of its files is there already.
        Write(to, $@"projects\C--work\{First}\tool-results\1.txt", "mine");
        Assert.Contains("other files", Assert.Throws<GraftException>(() => packages.Add(file, to, default)).Message);
        Assert.Equal("mine\n", Assert.Single(All(to)).Value);
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        var before = File.ReadAllBytes(file);
        Assert.Throws<OperationCanceledException>(() => ChatPackages.Save([ChatFiles.List(from, default).Chats[0]], file, stopped.Token));
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.False(File.Exists(file + ".tmp"));
    }
}
