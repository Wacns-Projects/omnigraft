using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class HookFileTests : IDisposable
{
    private const string Instance = "0123456789ABCDEF", Another = "FEDCBA9876543210", Program = @"C:\Some place\cli\omnigraft.exe";
    private const string Foreign = """{"type":"command","command":"guard.exe"}""";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-hook-" + Guid.NewGuid().ToString("N"));
    private readonly Account account;
    private readonly HookFile hook;

    public HookFileTests()
    {
        account = Named("work");
        hook = Made();
    }

    public void Dispose() { if (Directory.Exists(root)) Files.DeleteTree(root); }

    private Account Named(string name)
    {
        var account = new Account { Provider = Provider.Claude, Name = name, DataDir = Path.Combine(root, name, "data"), HomeDir = Path.Combine(root, name, "home") };
        Directory.CreateDirectory(account.HomeDir);
        return account;
    }

    // The temporary folder isn't one to start programs from, so the place isn't checked here.
    private HookFile Made(string program = Program, string instance = Instance, Action? beforeWrite = null) =>
        new(new AccountStore(Path.Combine(root, "own")), program, instance, _ => { }) { BeforeWrite = beforeWrite };

    private string Settings => HookFile.FileOf(account);
    private string Id => HookFile.HomeId(account.HomeDir!);
    private string[] Kept => Directory.Exists(Path.Combine(root, "own", "hooks")) ? Directory.GetFiles(Path.Combine(root, "own", "hooks")) : [];
    private void Save(string text) => File.WriteAllBytes(Settings, Encoding.UTF8.GetBytes(text));
    private string Text => Encoding.UTF8.GetString(File.ReadAllBytes(Settings));
    private string Ours(string program = Program, string instance = Instance) =>
        JsonSerializer.Serialize(new { type = "command", command = program, args = new[] { "hook", "claude", instance, Id }, timeout = 600 });
    private JsonElement Groups => JsonDocument.Parse(File.ReadAllText(Settings)).RootElement.GetProperty("hooks").GetProperty("PermissionRequest");

    private void Refused(string part, Account? other = null)
    {
        var before = File.Exists(Settings) ? File.ReadAllBytes(Settings) : null;
        var look = hook.Look(other ?? account);
        Assert.Equal(HookState.Unreadable, look.State);
        Assert.Contains(part, look.Problem);
        Assert.Contains(part, Assert.Throws<GraftException>(() => hook.Add(other ?? account)).Message);
        Assert.Contains(part, Assert.Throws<GraftException>(() => hook.Repair(other ?? account)).Message);
        Assert.Equal(before, File.Exists(Settings) ? File.ReadAllBytes(Settings) : null);
        Assert.Empty(Kept);
        Assert.Empty(Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories));
    }

    public static TheoryData<string> Variants => new()
    {
        "{}", "{ }", "{\n}", "{}\r\n", "  { \t}  \n\n", "\uFEFF{}", "\uFEFF{\r\n  \"a\": 1\r\n}\r\n",
        "{\"a\":1}", "{\"a\": 1, \"b\": [1, 2]}", "{\n  \"a\": 1\n}", "{\n  \"a\": 1 \n , \"b\" : 2 \n\n}\n",
        "{\"hooks\":{}}", "{\n  \"hooks\": {}\n}\n", "{\n  \"hooks\": {\n  },\n  \"z\": 1\n}\n", "{\"hooks\":{\"PermissionRequest\":[]}}", "{\n\t\"hooks\": {\n\t\t\"PermissionRequest\": [ ]\n\t}\n}",
        "{\r\n    \"hooks\": {\r\n        \"Stop\": [{\"hooks\": []}]\r\n    },\r\n    \"model\": \"x\"\r\n}\r\n",
        "{\n  \"hooks\": {\n    \"PermissionRequest\": [\n      {\n        \"matcher\": \"Bash\",\n        \"hooks\": [" + Foreign + "]\n      }\n    ]\n  }\n}\n",
        "{\"hooks\":{\"PermissionRequest\":[{\"hooks\":[" + Foreign + "]}],\"Stop\":[]},\"b\":2}",
        "{\n\t\"n\": [1.0, 1e5, 1E+2, -0, 12345678901234567890123, 0.10],\n\t\"n2\": 1.50\n}",
        "{\n  \"\\u0068ooks\": {\n    \"Permission\\u0052equest\": []\n  }\n}", "{\"p\\/q\":\"\\u00e9\\n\",\"é — 漢字 😀\":\"ü\"}",
        "{\n  \"mine\": { \"hooks\": { \"PermissionRequest\": 5 }, \"list\": [{ \"hooks\": 1, \"hooks\": 2 }] },\n  \"disableAllHooks\": true\n}\n",
        "{\"a\":\"\\\"hooks\\\": {\"}", "{\n \"a\": 1,\n \"hooks\": {\n  \"PermissionRequest\": [],\n  \"PreToolUse\": []\n }\n}", "{\r\n  \"a\": 1,\n  \"b\": 2\n}",
    };

    [Theory, MemberData(nameof(Variants))]
    public void TakingItOutAgainGivesTheSameBytes(string text)
    {
        Save(text);
        var before = File.ReadAllBytes(Settings);
        Assert.Equal(HookState.Off, hook.Look(account).State);
        hook.Add(account);
        Assert.Equal((HookState.On, text.Contains("disableAllHooks")), (hook.Look(account).State, hook.Look(account).AllOff));
        Assert.Equal(before, File.ReadAllBytes(Kept.Single(f => f.EndsWith(".backup"))));
        var added = File.ReadAllBytes(Settings);
        hook.Add(account);
        Assert.Equal(added, File.ReadAllBytes(Settings));
        Assert.True(hook.Remove(account));
        Assert.Equal(before, File.ReadAllBytes(Settings));
        Assert.Empty(Kept);
        Assert.False(hook.Remove(account));
    }

    public static TheoryData<string?, bool, bool> Orders
    {
        get
        {
            var all = new TheoryData<string?, bool, bool>();
            foreach (var text in ((IEnumerable<object[]>)Variants).Select(v => (string?)v[0]).Concat([null, "{\"hooks\":{\"SessionStart\":[ ]}}", "{\n  \"hooks\": {\n    \"SessionStart\": [\n      { \"hooks\": [" + Foreign + "] }\n    ]\n  }\n}\n", "{\"hooks\": {\t} }"]))
                foreach (var sayFirst in new[] { true, false }) foreach (var firstLeavesFirst in new[] { true, false }) all.Add(text, sayFirst, firstLeavesFirst);
            return all;
        }
    }

    [Theory, MemberData(nameof(Orders))]
    public void TwoKindsOfEntriesComeOutInAnyOrder(string? text, bool sayFirst, bool firstLeavesFirst)
    {
        if (text is not null) Save(text);
        var before = text is null ? null : File.ReadAllBytes(Settings);
        var (first, second) = sayFirst ? (HookKind.Say, HookKind.Ask) : (HookKind.Ask, HookKind.Say);
        hook.Add(account, first);
        var alone = Text;
        Assert.Equal((HookState.On, HookState.Off), (hook.Look(account, first).State, hook.Look(account, second).State));
        hook.Add(account, second);
        Assert.Equal((HookState.On, HookState.On), (hook.Look(account, first).State, hook.Look(account, second).State));
        Assert.Equal(before is null ? 3 : 4, Kept.Length);
        Assert.True(hook.Remove(account, firstLeavesFirst ? first : second));
        if (!firstLeavesFirst) Assert.Equal(alone, Text);
        Assert.Equal((firstLeavesFirst ? HookState.Off : HookState.On, firstLeavesFirst ? HookState.On : HookState.Off), (hook.Look(account, first).State, hook.Look(account, second).State));
        // Back again, and the other one out.
        hook.Add(account, firstLeavesFirst ? first : second);
        Assert.True(hook.Remove(account, firstLeavesFirst ? second : first));
        Assert.True(hook.Remove(account, firstLeavesFirst ? first : second));
        Assert.Equal(before, File.Exists(Settings) ? File.ReadAllBytes(Settings) : null);
        Assert.Empty(Kept);
    }

    [Theory]
    [InlineData(HookKind.Ask, HookKind.Say, HookKind.Hold)]
    [InlineData(HookKind.Hold, HookKind.Ask, HookKind.Say)]
    [InlineData(HookKind.Say, HookKind.Hold, HookKind.Ask)]
    [InlineData(HookKind.Hold, HookKind.Say, HookKind.Ask)]
    public void ThreeKindsOfEntriesLeaveNothingBehind(HookKind first, HookKind second, HookKind third)
    {
        foreach (var text in new[] { null, "{\n  \"model\": \"x\"\n}\n", "{\"hooks\": { }}" })
        {
            if (text is null) File.Delete(Settings); else Save(text);
            foreach (var kind in Enum.GetValues<HookKind>()) hook.Add(account, kind);
            Assert.All(Enum.GetValues<HookKind>(), k => Assert.Equal(HookState.On, hook.Look(account, k).State));
            foreach (var kind in new[] { first, second, third }) hook.Remove(account, kind);
            Assert.Equal(text, File.Exists(Settings) ? File.ReadAllText(Settings) : null);
        }
    }

    [Fact]
    public void TheEntryForMessagesStaysBesideTheSession()
    {
        hook.Add(account, HookKind.Say);
        var its = JsonDocument.Parse(Text).RootElement.GetProperty("hooks").GetProperty("SessionStart")[0];
        Assert.Equal("startup|resume", its.GetProperty("matcher").GetString());
        var handler = its.GetProperty("hooks")[0];
        Assert.Equal(["hook", "listen", "claude", Instance, Id], handler.GetProperty("args").EnumerateArray().Select(a => a.GetString()!));
        Assert.True(handler.GetProperty("async").GetBoolean());
        // Claude Code would wait for it at every start.
        Save(Text.Replace("true", "false"));
        Assert.Equal(HookState.Elsewhere, hook.Look(account, HookKind.Say).State);
        hook.Repair(account, HookKind.Say);
        Assert.Equal(HookState.On, hook.Look(account, HookKind.Say).State);
        Assert.Throws<GraftException>(() => hook.Repair(account));
    }

    [Fact]
    public void AMissingFileIsMadeAndDeletedAgain()
    {
        hook.Add(account);
        Assert.Equal($$"""
            {
              "hooks": {
                "PermissionRequest": [
                  {
                    "matcher": "*",
                    "hooks": [
                      {
                        "type": "command",
                        "command": "C:\\Some place\\cli\\omnigraft.exe",
                        "args": [
                          "hook",
                          "claude",
                          "{{Instance}}",
                          "{{Id}}"
                        ],
                        "timeout": 600
                      }
                    ]
                  }
                ]
              }
            }

            """.ReplaceLineEndings("\n"), Text);
        Assert.True(hook.Remove(account));
        Assert.False(File.Exists(Settings));
        Assert.Empty(Kept);
    }

    [Fact]
    public void AMadeFileStaysWhenSomethingElseWasPutInIt()
    {
        hook.Add(account);
        Save(Text.Replace("{\n  \"hooks\"", "{\n  \"model\": \"x\",\n  \"hooks\""));
        hook.Remove(account);
        Assert.Equal("{\n  \"model\": \"x\"\n}\n", Text);
    }

    [Theory]
    [InlineData("{\r\n\t\"a\": 1\r\n}", "{\r\n\t\"a\": 1,\r\n\t\"hooks\": {\r\n\t\t\"PermissionRequest\": [\r\n\t\t\t{\r\n\t\t\t\t\"matcher\": \"*\",")]
    [InlineData("{\n    \"hooks\": {\n        \"PermissionRequest\": []\n    }\n}", "{\n    \"hooks\": {\n        \"PermissionRequest\": [\n            {\n                \"matcher\": \"*\",")]
    [InlineData("{\"a\":1}", "{\"a\":1,\"hooks\":{\"PermissionRequest\":[{\"matcher\":\"*\",\"hooks\":[{\"type\":\"command\",")]
    public void ItIsWrittenLikeTheRest(string text, string start)
    {
        Save(text);
        hook.Add(account);
        Assert.StartsWith(start, Text);
        Assert.Equal(text.Contains('\r'), Text.Contains('\r'));
    }

    [Theory]
    [InlineData("", "mistake")]
    [InlineData("[]", "mistake")]
    [InlineData("null", "mistake")]
    [InlineData("{\"a\":1", "mistake")]
    [InlineData("{\"a\":1} x", "mistake")]
    [InlineData("{\"a\":1}{}", "mistake")]
    [InlineData("{\"a\":1,}", "mistake")]
    [InlineData("{ // mine\n\"a\":1}", "mistake")]
    [InlineData("{} /* mine */", "mistake")]
    [InlineData("{\"\\ud800\":1}", "mistake")]
    [InlineData("{\"hooks\":{},\"hooks\":{}}", "twice")]
    [InlineData("{\"hooks\":{},\"\\u0068ooks\":{}}", "twice")]
    [InlineData("{\"hooks\":{\"PermissionRequest\":[],\"PermissionRequest\":[]}}", "twice")]
    [InlineData("{\"hooks\":{\"PermissionRequest\":[{\"hooks\":[],\"hooks\":[]}]}}", "twice")]
    [InlineData("{\"hooks\":[]}", "expects")]
    [InlineData("{\"hooks\":null}", "expects")]
    [InlineData("{\"hooks\":{\"PermissionRequest\":{}}}", "expects")]
    [InlineData("{\"hooks\":{\"PermissionRequest\":[\"x\"]}}", "expects")]
    [InlineData("{\"hooks\":{\"PermissionRequest\":[{\"hooks\":{}}]}}", "expects")]
    public void AnUnexpectedFileIsLeftAlone(string text, string part)
    {
        Save(text);
        Refused(part);
    }

    [Fact]
    public void TextInAnotherEncodingIsLeftAlone()
    {
        File.WriteAllBytes(Settings, Encoding.Latin1.GetBytes("{\"a\":\"é\"}"));
        Refused("mistake");
        File.WriteAllBytes(Settings, Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("{}")).ToArray());
        Refused("mistake");
    }

    [Fact]
    public void AReadOnlyFileIsLeftAlone()
    {
        Save("{}");
        File.SetAttributes(Settings, FileAttributes.ReadOnly);
        Assert.Contains("read-only", Assert.Throws<GraftException>(() => hook.Add(account)).Message);
        Assert.Equal("{}", Text);
        Assert.Empty(Kept);
    }

    [Fact]
    public void OtherKindsOfAccountsAreRefused()
    {
        Refused("only for accounts of Claude", account with { Provider = Provider.Antigravity });
        Refused(Account.OnlyRead, account with { LimitsOnly = true });
        Refused("only reads", account with { IsPlace = true });
        Refused("only reads", account with { IsExport = true });
        Refused("Linux", account with { HomeDir = @"\\wsl$\Ubuntu\home\me\.claude" });
        Assert.False(File.Exists(Settings));
    }

    [Fact]
    public void ALinkedFileIsLeftAlone()
    {
        var real = Path.Combine(root, "dotfiles.json");
        File.WriteAllText(real, "{}");
        // Windows allows this only to some.
        try { File.CreateSymbolicLink(Settings, real); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Refused("is a link");
        File.Delete(real);
        Refusing();
        Assert.False(File.Exists(real));
        Assert.NotNull(new FileInfo(Settings).LinkTarget);

        void Refusing() => Assert.Contains("is a link", Assert.Throws<GraftException>(() => hook.Add(account)).Message);
    }

    [Fact]
    public void OnlyTheUsualFolderMayBeReachedThroughALink()
    {
        Save("{}");
        var link = Path.Combine(root, "link");
        Files.CreateJunction(link, Path.Combine(root, "work"));
        var linked = account with { HomeDir = Path.Combine(link, "home") };
        Refused("is a link", linked);
        // One without a data folder is the usual one.
        hook.Add(linked with { DataDir = null });
        Assert.Equal(HookState.On, hook.Look(linked with { DataDir = null }).State);
        // One that is there comes out, whatever the way to it.
        Assert.True(hook.Remove(linked));
        Assert.Equal("{}", Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherHandlerInOurGroupStays(bool first)
    {
        string Group(string handlers) => $$$"""{"hooks":{"PermissionRequest":[{"matcher":"*","hooks":[{{{handlers}}}]}]}}""";
        Save(Group(first ? Foreign + "," + Ours() : Ours() + "," + Foreign));
        Assert.Equal(HookState.On, hook.Look(account).State);
        hook.Remove(account);
        Assert.Equal(Group(Foreign), Text);
    }

    [Fact]
    public void AGroupThatWasChangedStays()
    {
        Save($$$"""{"hooks":{"PermissionRequest":[{"matcher":"Bash","hooks":[{{{Ours()}}}]}]}}""");
        hook.Remove(account);
        Assert.Equal("""{"hooks":{"PermissionRequest":[{"matcher":"Bash","hooks":[]}]}}""", Text);
    }

    [Fact]
    public void WhatWasAddedAfterOursStays()
    {
        Save("{\"a\":1}");
        hook.Add(account);
        Save(Text.Replace("}]}]}}", "}]},{\"hooks\":[" + Foreign + "]}],\"Stop\":[]},\"b\":2}"));
        hook.Remove(account);
        Assert.Equal("{\"a\":1,\"hooks\":{\"PermissionRequest\":[{\"hooks\":[" + Foreign + "]}],\"Stop\":[]},\"b\":2}", Text);
        Assert.Empty(Kept);
    }

    [Fact]
    public void AnEntryOfAnotherOmniGraftStays()
    {
        Save("{}");
        var other = Made(instance: Another);
        other.Add(account);
        var before = Text;
        Assert.Equal(HookState.Off, hook.Look(account).State);
        hook.Add(account);
        Assert.Equal((2, HookState.On), (Groups.GetArrayLength(), other.Look(account).State));
        hook.Remove(account);
        Assert.Equal(before, Text);
    }

    [Fact]
    public void ARepairChangesOnlyOurHandlerInItsPlace()
    {
        string Whole(string handler) => $$$"""{"x": 1.0, "hooks":{"PermissionRequest":[{"hooks":[{{{Foreign}}}, {{{handler}}} ]}, {"hooks":[]}]}}""";
        Save(Whole(Ours(@"D:\Old\omnigraft.exe")));
        Assert.Equal(HookState.Elsewhere, hook.Look(account).State);
        hook.Repair(account);
        Assert.Equal((Whole(Ours()), HookState.On), (Text, hook.Look(account).State));

        // One that isn't written as it is now, and one too many.
        Save(Whole(Ours().Replace("600", "60") + "," + Ours()));
        Assert.Equal(HookState.Elsewhere, hook.Look(account).State);
        hook.Repair(account);
        Assert.Equal(Whole(Ours()), Text);
    }

    [Fact]
    public void ARepairedEntryStillComesOutWithoutATrace()
    {
        const string text = "{\n  \"hooks\": {\n  }\n}\n";
        Save(text);
        Made(@"D:\Old\omnigraft.exe").Add(account);
        hook.Repair(account);
        Assert.Equal(HookState.On, hook.Look(account).State);
        hook.Remove(account);
        Assert.Equal(text, Text);
    }

    [Fact]
    public void ARepairNeverAddsAnEntry()
    {
        Save("{}");
        Assert.Contains("isn't in these settings", Assert.Throws<GraftException>(() => hook.Repair(account)).Message);
        Assert.Equal("{}", Text);
    }

    [Fact]
    public void AChangeJustBeforeWritingIsKept()
    {
        Save("{}");
        var times = 0;
        Made(beforeWrite: () => { if (times++ == 0) Save("{\"new\":1}"); }).Add(account);
        Assert.Equal((2, HookState.On), (times, hook.Look(account).State));
        hook.Remove(account);
        Assert.Equal("{\"new\":1}", Text);
    }

    [Fact]
    public void AFileThatAppearsMeanwhileIsKept()
    {
        var times = 0;
        Made(beforeWrite: () => { if (times++ == 0) Save("{\"new\":1}"); }).Add(account);
        hook.Remove(account);
        Assert.Equal("{\"new\":1}", Text);
    }

    [Fact]
    public void AFileThatChangesAllTheTimeIsLeftAlone()
    {
        Save("{}");
        var times = 0;
        Assert.Contains("keeps changing", Assert.Throws<GraftException>(() => Made(beforeWrite: () => Save($$"""{"n":{{++times}}}""")).Add(account)).Message);
        Assert.Equal((4, "{\"n\":4}"), (times, Text));
        Assert.Empty(Kept);
    }

    [Fact]
    public void TheFileKeepsItsAccessRules()
    {
        Save("{}");
        var file = new FileInfo(Settings);
        var access = file.GetAccessControl();
        access.SetAccessRuleProtection(true, false);
        using var identity = WindowsIdentity.GetCurrent();
        access.AddAccessRule(new(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        file.SetAccessControl(access);
        string Rules() => new FileInfo(Settings).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        var before = Rules();
        hook.Add(account);
        Assert.Equal(before, Rules());
        hook.Remove(account);
        Assert.Equal(before, Rules());
    }

    [Fact]
    public void OtherUsersCannotReadTheBackup()
    {
        Save("{}");
        var own = Directory.CreateDirectory(Path.Combine(root, "own"));
        var open = own.GetAccessControl();
        var world = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        open.AddAccessRule(new(world, FileSystemRights.Read, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        own.SetAccessControl(open);
        hook.Add(account);
        bool IsOpen(string ending) => new FileInfo(Assert.Single(Kept, f => f.EndsWith(ending))).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r => r.IdentityReference == world);
        Assert.True(IsOpen(".json"));
        Assert.False(IsOpen(".backup"));
        Assert.Equal("{}", File.ReadAllText(Kept.Single(f => f.EndsWith(".backup"))));
        hook.Remove(account);
        Assert.Empty(Kept);
    }

    [Fact]
    public void RemoveAllGoesOnAfterAFailure()
    {
        Account broken = Named("broken"), never = Named("never"), gone = Named("gone");
        foreach (var each in new[] { broken, account, gone }) hook.Add(each);
        foreach (var each in new[] { account, gone }) hook.Add(each, HookKind.Say);
        File.AppendAllText(HookFile.FileOf(broken), "// mine");
        File.WriteAllText(HookFile.FileOf(never), "{} // nothing of ours");
        // The last one isn't in the list any more.
        var left = Assert.Single(hook.RemoveAll([broken, never, account, account with { Name = "same" }, account with { LimitsOnly = true }]));
        Assert.Equal(HookFile.FileOf(broken), left.File);
        Assert.Contains("mistake", left.Problem);
        Assert.False(File.Exists(Settings));
        Assert.False(File.Exists(HookFile.FileOf(gone)));
        Assert.Equal(HookFile.HomeId(broken.HomeDir!) + ".json", Path.GetFileName(Assert.Single(Kept)));
    }

    [Fact]
    public void WhatIsWrongWithOneEventDoesNotKeepTheOtherEntryIn()
    {
        hook.Add(account, HookKind.Say);
        var its = System.Text.Json.Nodes.JsonNode.Parse(Text!)!;
        its["hooks"]!["PermissionRequest"] = "mine";
        File.WriteAllText(Settings, its.ToJsonString());
        hook.RemoveAll([account]);
        Assert.DoesNotContain("listen", Text);
        Assert.Contains("mine", Text);
    }

    [Fact]
    public void AFolderHasOneIdHoweverItIsWritten()
    {
        Assert.Equal(HookFile.HomeId(@"C:\Users\Me\.claude"), HookFile.HomeId(@"c:\users\ME\x\..\.claude\"));
        Assert.Matches("^[0-9a-f]{16}$", Id);
        Assert.Throws<ArgumentException>(() => Made(instance: "short"));
    }

    [Theory]
    // Owner, rules, and whether others can change it as a folder and as the root of a disk.
    [InlineData("O:SYD:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)", false, false)]
    [InlineData("O:SYD:(A;OICI;FA;;;SY)(A;OICIIO;FA;;;CO)(A;OICIIO;0x1301bf;;;AU)", false, false)]
    [InlineData("O:SYD:(A;OICI;FA;;;SY)(A;OICI;0x1301bf;;;AU)", true, true)]
    [InlineData("O:SYD:(A;;0x4;;;AU)", true, false)]
    [InlineData("O:SYD:(A;;0x2;;;BU)", true, false)]
    [InlineData("O:SYD:(A;;0x40;;;BU)", true, true)]
    [InlineData("O:SYD:(A;;0x40000;;;WD)", true, true)]
    [InlineData("O:SYD:(A;;0x80000;;;WD)", true, true)]
    [InlineData("O:SYD:(D;;FA;;;BU)", false, false)]
    // The owner is somebody else.
    [InlineData("O:BUD:(A;;FA;;;SY)", true, true)]
    // Marks of apps, which let no other person in.
    [InlineData("O:SYD:(A;OICI;FA;;;S-1-15-3-1-2-3)(A;OICI;FA;;;AC)", false, false)]
    public void AProgramIsOnlyStartedFromWhereOthersCanChangeNothing(string rules, bool folder, bool disk)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var access = new DirectorySecurity();
        access.SetSecurityDescriptorSddlForm(rules);
        Assert.Equal((folder, disk), (HookProgram.OthersCanChange(access, false, identity.User!), HookProgram.OthersCanChange(access, true, identity.User!)));
    }

    [Fact]
    public void TheWholeWayToTheProgramIsChecked()
    {
        HookProgram.RequireOwnPlace(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "");
        // Open to everybody further up, and not in the folder itself.
        var open = Directory.CreateDirectory(Path.Combine(root, "open"));
        var access = open.GetAccessControl();
        access.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.Modify, AccessControlType.Allow));
        open.SetAccessControl(access);
        var program = Path.Combine(open.CreateSubdirectory("cli").FullName, "omnigraft.exe");
        File.WriteAllText(program, "");
        Assert.Contains("Other people", Assert.Throws<GraftException>(() => HookProgram.Require(program)).Message);
        Files.CreateJunction(Path.Combine(root, "way"), open.FullName);
        Assert.Contains("is a link", Assert.Throws<GraftException>(() => HookProgram.Require(Path.Combine(root, "way", "cli", "omnigraft.exe"))).Message);
        Assert.Contains("isn't there", Assert.Throws<GraftException>(() => HookProgram.Require(Path.Combine(root, "omnigraft.exe"))).Message);
        Assert.Contains("on a disk of this PC", Assert.Throws<GraftException>(() => HookProgram.Require(@"\\server\share\omnigraft.exe")).Message);

        // Nothing is written then.
        Save("{}");
        var strict = new HookFile(new AccountStore(Path.Combine(root, "own")), program, Instance);
        Assert.Throws<GraftException>(() => strict.Add(account));
        Assert.Equal("{}", Text);
        Assert.Empty(Kept);
    }

    [Fact]
    public void An_account_that_leaves_takes_its_entry_along()
    {
        var store = new AccountStore(Path.Combine(root, "own"));
        var leaves = store.Add(Provider.Claude, "leaves");
        new HookFile(store, Program, HookFile.InstanceOf(store.Root), _ => { }).Add(leaves);
        new HookFile(store, Program, HookFile.InstanceOf(store.Root), _ => { }).Add(leaves, HookKind.Say);
        Assert.Contains("PermissionRequest", File.ReadAllText(HookFile.FileOf(leaves)));
        store.Remove(Provider.Claude, "leaves", deleteData: false);
        Assert.False(File.Exists(HookFile.FileOf(leaves)));
    }

    [Fact]
    public void Settings_without_our_entry_do_not_stop_an_account_from_leaving()
    {
        var store = new AccountStore(Path.Combine(root, "own"));
        var file = HookFile.FileOf(store.Add(Provider.Claude, "leaves"));
        Files.WriteAtomic(file, "{ broken");
        store.Remove(Provider.Claude, "leaves", deleteData: false);
        Assert.Equal("{ broken", File.ReadAllText(file));
        Assert.DoesNotContain(store.All(), a => a.Name == "leaves");
    }
}
