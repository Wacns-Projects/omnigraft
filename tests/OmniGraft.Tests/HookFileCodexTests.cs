using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class HookFileCodexTests : IDisposable
{
    private const string Instance = "0123456789abcdef", Program = @"C:\Some place\cli\omnigraft.exe", Empty = """{"hooks":[]}""";
    private const string Foreign = """{"hooks":[{"type":"command","command":"guard.exe"}]}""", Another = """{"matcher":"Bash","hooks":[{"type":"command","command":"other.exe"}]}""";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-codex-hook-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;
    private readonly HookFile hook;

    public HookFileCodexTests()
    {
        account = new() { Provider = Provider.ChatGpt, Name = "work", DataDir = Path.Combine(root, "work", "data"), HomeDir = Path.Combine(root, "work", "home") };
        Directory.CreateDirectory(account.HomeDir);
        hook = Made();
    }

    public void Dispose() { if (Directory.Exists(root)) Files.DeleteTree(root); }

    private HookFile Made(string program = Program) => new(new AccountStore(Path.Combine(root, "own")), program, Instance, _ => { });
    private string Settings => HookFile.FileOf(account);
    private string Id => HookFile.HomeId(account.HomeDir!);
    private string[] Kept => Directory.Exists(Path.Combine(root, "own", "hooks")) ? Directory.GetFiles(Path.Combine(root, "own", "hooks")) : [];
    private void Save(string text) => File.WriteAllText(Settings, text);
    private void Config(string text, string name = "config.toml") => File.WriteAllText(Path.Combine(account.HomeDir!, name), text);
    private string Text => Encoding.UTF8.GetString(File.ReadAllBytes(Settings));
    private static string List(params string[] groups) => $$$"""{"hooks":{"PermissionRequest":[{{{string.Join(",", groups)}}}]}}""";
    private string Ours(string program = Program, string matcher = "^(Bash|apply_patch)$") => $$$"""{"matcher":"{{{matcher}}}","hooks":[{{{Handler(program)}}}]}""";
    private string Handler(string program = Program) => $$"""{"type":"command","command":{{JsonSerializer.Serialize($"& '{program}' hook codex {Instance} {Id}", new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })}},"timeout":40,"statusMessage":"Asking in OmniGraft for up to 30 seconds"}""";
    private string Hash(string program = Program) => CodexConfig.HashOf("^(Bash|apply_patch)$", $"& '{program}' hook codex {Instance} {Id}", 40, "Asking in OmniGraft for up to 30 seconds");
    private string Trust(string hash, int group = 0, string more = "", string? file = null) => $"[hooks.state]\n\n[hooks.state.'{file ?? Settings}:permission_request:{group}:0']\ntrusted_hash = \"{hash}\"\n{more}";

    /// Everybody who trusted the entry would have to review it again if any of this changed.
    [Fact]
    public void TheEntryIsFrozen()
    {
        var bytes = HookText.With(null, "hooks.json", Program, Instance, "fedcba9876543210", HookKind.Ask, true).Bytes;
        Assert.Equal("""
            {
              "hooks": {
                "PermissionRequest": [
                  {
                    "matcher": "^(Bash|apply_patch)$",
                    "hooks": [
                      {
                        "type": "command",
                        "command": "& 'C:\\Some place\\cli\\omnigraft.exe' hook codex 0123456789abcdef fedcba9876543210",
                        "timeout": 40,
                        "statusMessage": "Asking in OmniGraft for up to 30 seconds"
                      }
                    ]
                  }
                ]
              }
            }

            """.ReplaceLineEndings("\n"), Encoding.UTF8.GetString(bytes));
        Assert.Equal((":permission_request:0:0", "sha256:b3d61c5407acfbf4310b03057d3ecaf7239de89b84c169427880df5ab7633584"), new HookText(bytes, "hooks.json", Instance, "fedcba9876543210", HookKind.Ask, true).Trusted);
    }

    /// The same for the one about helper agents.
    [Fact]
    public void TheEntryForHelpersIsFrozenAndStandsBesideTheOther()
    {
        var bytes = HookText.With(null, "hooks.json", Program, Instance, "fedcba9876543210", HookKind.Hold, true).Bytes;
        var handler = JsonDocument.Parse(bytes).RootElement.GetProperty("hooks").GetProperty("PreToolUse")[0];
        Assert.Equal("^spawn_agent$", handler.GetProperty("matcher").GetString());
        Assert.Equal("""{"type":"command","command":"& 'C:\\Some place\\cli\\omnigraft.exe' hook hold codex 0123456789abcdef fedcba9876543210","timeout":40,"statusMessage":"Looking in OmniGraft whether enough of the limits is left"}""",
            JsonSerializer.Serialize(handler.GetProperty("hooks")[0], new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        var (place, hash) = new HookText(bytes, "hooks.json", Instance, "fedcba9876543210", HookKind.Hold, true).Trusted!.Value;
        Assert.Equal(":pre_tool_use:0:0", place);
        Assert.NotEqual(CodexConfig.HashOf("^spawn_agent$", "a", 40, "b"), CodexConfig.HashOf("^spawn_agent$", "a", 40, "b", "pre_tool_use"));

        hook.Add(account);
        var alone = Text;
        hook.Add(account, HookKind.Hold);
        Assert.Equal((HookState.On, HookState.On), (hook.Look(account).State, hook.Look(account, HookKind.Hold).State));
        Config(Trust(Hash()));
        Assert.Equal((HookTrust.Trusted, HookTrust.NeedsReview), (hook.Look(account).Trust, hook.Look(account, HookKind.Hold).Trust));
        hook.Remove(account, HookKind.Hold);
        Assert.Equal(alone, Text);
        // The first made the file, and the last takes it away.
        hook.Add(account, HookKind.Hold);
        hook.Remove(account);
        Assert.Equal(HookState.On, hook.Look(account, HookKind.Hold).State);
        hook.Remove(account, HookKind.Hold);
        Assert.False(File.Exists(Settings));
        Assert.Empty(Kept);
    }

    [Fact]
    public void TheHashIsTheOneThatCodexCounts()
    {
        // As Codex 0.163.0 wrote it for this very entry.
        const string program = "C:\\Zoë's & <b> \U0001F600\\cli\\omnigraft.exe";
        var bytes = HookText.With(null, "hooks.json", program, Instance, "fedcba9876543210", HookKind.Ask, true).Bytes;
        var text = new HookText(bytes, "hooks.json", Instance, "fedcba9876543210", HookKind.Ask, true);
        Assert.True(text.IsRight(program));
        Assert.Equal("sha256:e413d7b3e88e4e361f5ce54ec23f899edaa1b3a54125a23717e1c438e6736aa2", text.Trusted!.Value.Hash);
    }

    [Theory]
    [InlineData("'")]
    [InlineData("\u2018")]
    [InlineData("\u2019")]
    [InlineData("\u201A")]
    [InlineData("\u201B")]
    [InlineData("''")]
    [InlineData("'\u2019")]
    public void EveryQuoteInThePathIsDoubled(string quote)
    {
        var program = $@"C:\it{quote}s here\omnigraft.exe";
        Made(program).Add(account);
        var line = JsonDocument.Parse(Text).RootElement.GetProperty("hooks").GetProperty("PermissionRequest")[0].GetProperty("hooks")[0].GetProperty("command").GetString()!;
        Assert.Equal($@"& 'C:\it{string.Concat(quote.Select(q => $"{q}{q}"))}s here\omnigraft.exe' hook codex {Instance} {Id}", line);
        Assert.Equal(HookState.On, Made(program).Look(account).State);
        Assert.Equal(HookState.Elsewhere, hook.Look(account).State);
        Assert.True(hook.Remove(account));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"hooks\":{}}")]
    [InlineData("{\n  \"description\": \"mine\",\n  \"hooks\": {\n    \"PermissionRequest\": [ ]\n  }\n}\n")]
    [InlineData("{\r\n\t\"hooks\": {\r\n\t\t\"PermissionRequest\": [\r\n\t\t\t" + Foreign + "\r\n\t\t],\r\n\t\t\"Stop\": []\r\n\t}\r\n}")]
    [InlineData("{\"hooks\":{\"PermissionRequest\":[" + Foreign + "," + Another + "]}}")]
    public void TakingItOutAgainGivesTheSameBytes(string text)
    {
        Save(text);
        Assert.Equal(HookState.Off, hook.Look(account).State);
        hook.Add(account);
        Assert.Equal(HookState.On, hook.Look(account).State);
        Assert.Equal(2, Kept.Length);
        Assert.True(hook.Remove(account));
        Assert.Equal(text, Text);
        Assert.Empty(Kept);
        Assert.False(hook.Remove(account));
    }

    [Fact]
    public void AMissingFileIsMadeAndDeletedAgain()
    {
        Assert.EndsWith("hooks.json", Settings);
        hook.Add(account);
        Assert.Equal(hook.Lines(account), Text);
        Assert.True(hook.Remove(account));
        Assert.False(File.Exists(Settings));
        Assert.Empty(Kept);
    }

    [Fact]
    public void ThoseOfOthersBehindOursKeepTheirPlace()
    {
        Save(List(Foreign, Ours(), Another));
        Assert.True(hook.Remove(account));
        Assert.Equal(List(Foreign, Empty, Another), Text);
        hook.Add(account);
        Assert.Equal(List(Foreign, Ours(), Another), Text);
        hook.Remove(account);
        Assert.Equal(List(Foreign, Empty, Another), Text);
        // Nothing is behind it any more.
        Save(List(Foreign, Empty));
        hook.Add(account);
        Assert.Equal(List(Foreign, Ours()), Text);
        hook.Remove(account);
        Assert.Equal(List(Foreign), Text);
    }

    [Fact]
    public void ALeftPlaceIsFilledHoweverItIsWritten()
    {
        Save("{\n  \"hooks\": {\n    \"PermissionRequest\": [\n      { \"hooks\": [ ] },\n      " + Foreign + "\n    ]\n  }\n}\n");
        hook.Add(account);
        Assert.Equal(HookState.On, hook.Look(account).State);
        Assert.Equal(2, JsonDocument.Parse(Text).RootElement.GetProperty("hooks").GetProperty("PermissionRequest").GetArrayLength());
        hook.Remove(account);
        Assert.Contains("\n      " + Empty + ",\n      " + Foreign + "\n", Text);
    }

    [Fact]
    public void AMadeFileStaysForTheOthersInIt()
    {
        hook.Add(account);
        Save(List(Ours(), Foreign));
        hook.Remove(account);
        Assert.Equal(List(Empty, Foreign), Text);
        Assert.Empty(Kept);
    }

    [Fact]
    public void AnotherHandlerInOurGroupStays()
    {
        const string mine = """{"type":"command","command":"mine.exe"}""";
        Save(List(Ours().Replace("}]}", "}," + mine + "]}"), Foreign));
        Assert.Equal(HookState.On, hook.Look(account).State);
        hook.Remove(account);
        Assert.Equal(List($$$"""{"matcher":"^(Bash|apply_patch)$","hooks":[{{{mine}}}]}""", Foreign), Text);
    }

    [Fact]
    public void ARepairPutsAnEntryRightInItsPlace()
    {
        Save(List(Foreign, Ours(@"D:\Old\omnigraft.exe"), Another));
        Assert.Equal(HookState.Elsewhere, hook.Look(account).State);
        hook.Repair(account);
        Assert.Equal(List(Foreign, Ours(), Another), Text);
        // One that is asked for other tools is another entry for Codex.
        Save(List(Ours(matcher: "*")));
        Assert.Equal(HookState.Elsewhere, hook.Look(account).State);
        hook.Repair(account);
        Assert.Equal(HookState.On, hook.Look(account).State);
        Assert.Single(Text.Split(Handler()).Skip(1));
    }

    [Theory]
    [InlineData("\uFEFF{}", "invisible mark")]
    [InlineData("{\"disableAllHooks\":true}", "disableAllHooks")]
    [InlineData("{\"hooks\":{},\"x\":1}", "“x”")]
    [InlineData("{ // mine\n}", "mistake")]
    [InlineData("{\"hooks\":{},}", "mistake")]
    [InlineData("{\"hooks\":{},\"hooks\":{}}", "twice")]
    [InlineData("{\"hooks\":[]}", "Codex expects")]
    public void NothingIsAddedToAFileThatCodexPassesOver(string text, string part)
    {
        File.WriteAllBytes(Settings, Encoding.UTF8.GetBytes(text));
        var look = hook.Look(account);
        Assert.Contains(part, look.Problem ?? look.Blocked);
        Assert.Contains(part, Assert.Throws<GraftException>(() => hook.Add(account)).Message);
        Assert.Equal(Encoding.UTF8.GetBytes(text), File.ReadAllBytes(Settings));
        Assert.Empty(Kept);
    }

    [Fact]
    public void AnEntryInAFileThatCodexPassesOverStillComesOut()
    {
        Save($$"""{"x":1,{{List(Ours())[1..]}}""");
        Assert.Equal(HookState.On, hook.Look(account).State);
        Assert.Contains("“x”", hook.Look(account).Blocked);
        Assert.True(hook.Remove(account));
        Assert.DoesNotContain("omnigraft", Text);
    }

    [Theory]
    [InlineData("[features]\nhooks = false", "hooks = false", true)]
    [InlineData("features.hooks = false", "hooks = false", true)]
    [InlineData("[[hooks.PermissionRequest]]\nmatcher = \"*\"", "config.toml of this account has some", false)]
    [InlineData("hooks = { Stop = [] }", "config.toml of this account has some", false)]
    [InlineData("approvals_reviewer = \"auto_review\"", "automatic reviewer", false)]
    [InlineData("approvals_reviewer = 'user'\n[features]\nhooks = true\n[hooks.state]", null, false)]
    public void WhatConfigSaysCanStandInTheWay(string config, string? part, bool allOff)
    {
        Config(config);
        Assert.Equal(allOff, hook.Look(account).AllOff);
        if (part is null) { Assert.Null(hook.Look(account).Blocked); hook.Add(account); Assert.Equal(HookState.On, hook.Look(account).State); return; }
        Assert.Contains(part, hook.Look(account).Blocked);
        Assert.Contains(part, Assert.Throws<GraftException>(() => hook.Add(account)).Message);
        Assert.False(File.Exists(Settings));
        Assert.Empty(Kept);
        // One that is there can go all the same.
        Save(List(Ours()));
        Assert.Contains(part, hook.Look(account).Blocked);
        Assert.True(hook.Remove(account));
    }

    [Fact]
    public void AnAccountThatNeverAsksIsKnown()
    {
        Assert.False(hook.Look(account).NeverAsks);
        Config("approval_policy = \"never\"");
        Assert.True(hook.Look(account).NeverAsks);
        Config("approval_policy = { granular = { rules = true } }");
        Assert.False(hook.Look(account).NeverAsks);
    }

    [Fact]
    public void WhetherCodexTrustsItIsRead()
    {
        Assert.Null(hook.Look(account).Trust);
        Save(List(Foreign, Ours()));
        void Is(HookTrust trust) => Assert.Equal(trust, hook.Look(account).Trust);
        Is(HookTrust.NeedsReview);
        Config("model = \"x\"");
        Is(HookTrust.NeedsReview);
        Config(Trust(Hash(), 1));
        var before = File.ReadAllText(Path.Combine(account.HomeDir!, "config.toml"));
        Is(HookTrust.Trusted);
        // Codex writes the path as it is on the disk, and in the other kind of quotes when it has one in it.
        Config(Trust(Hash(), 1, file: Settings.ToUpperInvariant()));
        Is(HookTrust.Trusted);
        Config($"[hooks.state.\"{Settings.Replace(@"\", @"\\")}:permission_request:1:0\"]\ntrusted_hash = \"{Hash()}\"");
        Is(HookTrust.Trusted);
        Config(Trust(Hash()));
        Is(HookTrust.NeedsReview);
        Config(Trust(Hash(@"D:\Old\omnigraft.exe"), 1));
        Is(HookTrust.NeedsReview);
        Config(Trust(Hash(), 1, "enabled = false"));
        Is(HookTrust.SwitchedOff);
        Config(Trust(Hash(), 1, "enabled = true"));
        Is(HookTrust.Trusted);
        Config(Trust("sha512:1", 1));
        Is(HookTrust.Unknown);
        Config(Trust(Hash(), 1) + "= broken");
        Is(HookTrust.Unknown);
        Config("");
        Config(Trust(Hash(), 1), "other.config.toml");
        Is(HookTrust.TrustedInProfile);
        Config(Trust(Hash(), 1, "enabled = false"), "other.config.toml");
        Is(HookTrust.NeedsReview);

        // Taken out and put back, it is trusted as before, and nothing of Codex's was changed.
        Config(before);
        hook.Remove(account);
        hook.Add(account);
        Is(HookTrust.Trusted);
        Assert.Equal(before, File.ReadAllText(Path.Combine(account.HomeDir!, "config.toml")));
    }

    [Fact]
    public void AnEntryBehindOursInItsGroupIsNoticed()
    {
        const string Mine = """{"type":"command","command":"mine"}""";
        void Is(bool isFollowed, string handlers)
        {
            Save(List($$"""{"matcher":"^(Bash|apply_patch)$","hooks":[{{handlers}}]}"""));
            Assert.Equal((HookState.On, isFollowed), hook.Look(account) is var look ? (look.State, look.IsFollowed) : default);
        }
        Is(false, Handler());
        Is(false, $"{Mine},{Handler()}");
        Is(true, $"{Handler()},{Mine}");
        hook.Remove(account);
        Assert.False(hook.Look(account).IsFollowed);
    }

    [Fact]
    public void MessagesNeedNoEntry()
    {
        Assert.NotNull(HookFile.IdOf(account));
        Assert.Contains("only for accounts of Claude", hook.Look(account, HookKind.Say).Problem);
        Assert.Contains("only for accounts of Claude", Assert.Throws<GraftException>(() => hook.Add(account, HookKind.Say)).Message);
        Assert.Contains("Codex can't start", hook.Look(account with { HomeDir = @"\\wsl$\Ubuntu\home\me\.codex" }).Problem);
        Assert.False(File.Exists(Settings));
    }

    [Fact]
    public void RemoveAllTakesBothAppsAlong()
    {
        var claude = account with { Provider = Provider.Claude };
        var gone = account with { Name = "gone", HomeDir = Path.Combine(root, "gone", "home") };
        Directory.CreateDirectory(gone.HomeDir!);
        // Even in one folder.
        foreach (var each in new[] { account, claude, gone }) hook.Add(each);
        Assert.Empty(hook.RemoveAll([account, claude]));
        foreach (var each in new[] { account, claude, gone }) Assert.False(File.Exists(HookFile.FileOf(each)));
        Assert.Empty(Kept);
        hook.Add(account);
        File.AppendAllText(Settings, "// mine");
        Assert.Equal(Settings, Assert.Single(hook.RemoveAll([])).File);
    }

    [Fact]
    public void AnAccountThatLeavesTakesItsEntryAlong()
    {
        var store = new AccountStore(Path.Combine(root, "own"));
        var leaves = store.Add(Provider.ChatGpt, "leaves");
        new HookFile(store, Program, HookFile.InstanceOf(store.Root), _ => { }).Add(leaves);
        Assert.True(File.Exists(HookFile.FileOf(leaves)));
        store.Remove(Provider.ChatGpt, "leaves", deleteData: false);
        Assert.False(File.Exists(HookFile.FileOf(leaves)));
    }

    [Fact]
    public void AMissingProgramIsNamedWithItsApp() =>
        Assert.Contains("Codex would have to start it", Assert.Throws<GraftException>(() => HookProgram.Require(Path.Combine(root, "omnigraft.exe"), "Codex")).Message);

    [Fact]
    public void TomlIsRead()
    {
        var all = Toml.Parse(""""
            # a note
            a = "one # two\n\u00e9" # and more
            'b.c' = 'C:\x'
            n = 1_000
            when = 1979-05-27 07:32:00Z
            d.e . "f" = true
            long = ''''
            It's
              here'''
            folded = """one \
               two"""
            list = [ 1, "]", # note
              { x = 1, y = ['a',], }, ]
            [t.'u:v']
            k = false
            [[many]]
            i = 1
            [[many]]
            i = "two"
            [many.under]
            z = ""
            """")!;
        Assert.Equal("one # two\né", all["a"]);
        Assert.Equal(@"C:\x", all["b.c"]);
        Assert.Equal(new Toml.Raw("1_000"), all["n"]);
        Assert.Equal(new Toml.Raw("1979-05-27 07:32:00Z"), all["when"]);
        Assert.Equal(true, Assert.IsType<Dictionary<string, object>>(Assert.IsType<Dictionary<string, object>>(all["d"])["e"])["f"]);
        Assert.Equal(3, Assert.IsType<List<object>>(all["list"]).Count);
        Assert.Equal(false, Assert.IsType<Dictionary<string, object>>(Assert.IsType<Dictionary<string, object>>(all["t"])["u:v"])["k"]);
        var many = Assert.IsType<List<object>>(all["many"]);
        Assert.Equal((2, "two"), (many.Count, Assert.IsType<Dictionary<string, object>>(many[1])["i"]));
        Assert.Equal("one two", all["folded"]);
        Assert.Equal("'\nIt's\n  here", all["long"]);
        Assert.Empty(Toml.Parse("")!);
        Assert.Empty(Toml.Read(Path.Combine(root, "none.toml"))!);
        foreach (var wrong in new[] { "a", "a = ", "a = 1\na = 2", "[a", "a = \"x", "a = \"\\q\"", "a = 1 b = 2", "c = \"\" d", "a = [1 2", "a = {b = 1", "= 1", "a = 1\n[a]", "a = " + new string('[', 5000) })
            Assert.True(Toml.Parse(wrong) is null, wrong);
    }
}
