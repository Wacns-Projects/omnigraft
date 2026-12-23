using System.Diagnostics;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatResumeTests : IDisposable
{
    private const string Id = "0b7f8a52-3c1d-4f7e-9a55-1c2d3e4f5a6b";
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(root, true);

    private Account Account(Provider provider, string name = "work") =>
        new() { Provider = provider, Name = name, DataDir = Path.Combine(root, name, "data"), HomeDir = Path.Combine(root, name, "home") };
    private Chat Made(Provider provider, string? folder = null) => new(Account(provider), Id, Path.Combine(root, "none.jsonl"), "A title", folder ?? root, Now.AddDays(-1));

    [Fact]
    public void EachToolGetsItsOwnArguments()
    {
        Assert.Equal(["--resume", Id], ChatResume.Arguments(Made(Provider.Claude)));
        Assert.Equal(["resume", Id], ChatResume.Arguments(Made(Provider.ChatGpt)));
        Assert.Equal(["--conversation", Id], ChatResume.Arguments(Made(Provider.Antigravity)));
        foreach (var bad in new[] { "", "--dangerous", Id + " x", "{" + Id + "}", Id + "\n", "1&calc" })
        {
            Assert.Throws<GraftException>(() => ChatResume.Arguments(Made(Provider.Claude) with { Id = bad }));
            Assert.Contains("ID", ChatResume.Of(Made(Provider.Claude) with { Id = bad }).Refusal);
        }
    }

    [Fact]
    public void ItOpensInAFolderThatIsStillThere()
    {
        Assert.Equal(new ChatResume(null, root), ChatResume.Of(Made(Provider.ChatGpt)));
        // An agent's own copy of the project is gone, and the project is still there.
        var copy = Path.Combine(root, ".claude", "worktrees", "gone");
        Assert.Equal(new ChatResume(null, root), ChatResume.Of(Made(Provider.Claude, copy)));
        foreach (var provider in new[] { Provider.ChatGpt, Provider.Antigravity }) Assert.Contains("isn’t there any more", ChatResume.Of(Made(provider, copy)).Refusal);
        Assert.Contains("isn’t there any more", ChatResume.Of(Made(Provider.Claude, Path.Combine(root, "gone"))).Refusal);
        Assert.Contains("isn’t recorded", ChatResume.Of(Made(Provider.Claude, "")).Refusal);
        foreach (var elsewhere in new[] { @"\\server\share", @"\\?\C:\", "/home/me/shop", "shop", "C:", @"..\shop", "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" })
            Assert.Contains("isn’t on a drive of this PC", ChatResume.Of(Made(Provider.Claude, elsewhere)).Refusal);
    }

    [Fact]
    public void AChosenFolderTakesThePlaceOfALostOne()
    {
        var gone = Path.Combine(root, "gone");
        foreach (var folder in new[] { gone, "", @"\server\share" })
        {
            Assert.True(ChatResume.Of(Made(Provider.Claude, folder)).NeedsFolder);
            Assert.False(ChatResume.Of(Made(Provider.Antigravity, folder)).NeedsFolder);
            Assert.Equal(new ChatResume(null, root), ChatResume.Of(Made(Provider.Claude, folder), root));
            Assert.Equal(new ChatResume(null, root), ChatResume.Of(Made(Provider.ChatGpt, folder), root));
        }
        Assert.Contains("only in its own folder", ChatResume.Of(Made(Provider.Antigravity), root).Refusal);
        foreach (var bad in new[] { gone, @"\server\share", "" }) Assert.NotNull(ChatResume.Of(Made(Provider.Claude), bad).Refusal);
        // What else is wrong isn't mended by a folder.
        var archived = Made(Provider.ChatGpt, gone) with { Archived = true };
        Assert.False(ChatResume.Of(archived).NeedsFolder);
        Assert.Contains("archived", ChatResume.Of(archived, root).Refusal);
    }

    [Fact]
    public void ClaudeNeedsThePathOfARecordKeptUnderAnotherFolder()
    {
        var chat = Made(Provider.Claude);
        string Under(string folder) => Path.Combine(chat.Home.HomeDir!, "projects", string.Concat(folder.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')), Id + ".jsonl");
        var kept = chat with { File = Under(root) };
        Assert.True(ChatResume.IsKeptUnder(kept, root));
        Assert.True(ChatResume.IsKeptUnder(kept, root.ToUpperInvariant() + Path.DirectorySeparatorChar));
        Assert.False(ChatResume.IsKeptUnder(kept, Path.Combine(root, "other")));
        Assert.True(ChatResume.IsKeptUnder(Made(Provider.ChatGpt), Path.Combine(root, "other")));

        Assert.Contains("no conversation", Assert.Throws<GraftException>(() => ChatResume.FromAnywhere(chat.Home, Id)).Message);
        var (old, late) = (Under(@"X:\old"), Under(@"X:\late"));
        foreach (var file in new[] { old, late }) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, ""); }
        File.SetLastWriteTimeUtc(old, Now.AddDays(-3).UtcDateTime);
        File.SetLastWriteTimeUtc(late, Now.AddDays(-1).UtcDateTime);
        Assert.Equal(["--resume", late], ChatResume.FromAnywhere(chat.Home, Id));

        // A copy that was only touched later doesn't go on longer.
        foreach (var (file, day) in new[] { (old, 9), (late, 2) })
            File.WriteAllText(file, JsonSerializer.Serialize(new { type = "user", sessionId = Id, cwd = @"X:\old", timestamp = $"2026-01-0{day}T10:00:00Z", message = new { role = "user", content = "Hello" } }) + "\n");
        File.SetLastWriteTimeUtc(old, Now.AddDays(-3).UtcDateTime);
        File.SetLastWriteTimeUtc(late, Now.AddDays(-1).UtcDateTime);
        Assert.Equal(["--resume", old], ChatResume.FromAnywhere(chat.Home, Id));
        Assert.Equal(old, new ClaudeChats().List(chat.Home, default).Chats.Single().File);
        Assert.Equal(["resume", Id], ChatResume.FromAnywhere(Account(Provider.ChatGpt), Id));
        Assert.Throws<GraftException>(() => ChatResume.FromAnywhere(chat.Home, @"..\" + Id));
        Assert.Equal(["--resume", old, "--fork-session"], ChatResume.FromAnywhere(chat.Home, Id, copy: true));
        Assert.Equal(["fork", Id], ChatResume.FromAnywhere(Account(Provider.ChatGpt), Id, copy: true));
        Assert.Throws<GraftException>(() => ChatResume.FromAnywhere(Account(Provider.Antigravity), Id, copy: true));
    }

    [Fact]
    public void WhatCannotGoOnSaysWhy()
    {
        var chat = Made(Provider.ChatGpt);
        Assert.Contains("archived", ChatResume.Of(chat with { Archived = true }).Refusal);
        Assert.Null(ChatResume.Of(Made(Provider.Claude) with { Archived = true }).Refusal);
        Assert.Equal("Only there.", ChatResume.Of(chat with { OnlyRead = "Only there." }).Refusal);
        Assert.Contains("added folder", ChatResume.Of(chat with { Home = chat.Home with { IsPlace = true } }).Refusal);
        Assert.Contains("limits", ChatResume.Of(chat with { Home = chat.Home with { LimitsOnly = true } }).Refusal);
    }

    [Fact]
    public void TheAccountIsFoundByItsFolderWhenItWasRenamed()
    {
        var chat = Made(Provider.Claude);
        var renamed = chat.Home with { Name = "client" };
        // Another account has the old name by now.
        var other = Account(Provider.Claude, "elsewhere") with { Name = "work" };
        Assert.Same(renamed, ChatResume.Current(chat, [Core.Account.Default(Provider.Claude), other, renamed]));
        Assert.Throws<GraftException>(() => ChatResume.Current(chat, [Core.Account.Default(Provider.Claude), other]));
        Assert.True(ChatResume.Current(chat with { Home = Core.Account.Default(Provider.Claude) }, [other, Core.Account.Default(Provider.Claude)]).IsDefault);
    }

    [Fact]
    public void AnOpenClaudeChatIsKnownByItsProcess()
    {
        var chat = Made(Provider.Claude);
        string? Caution() => ChatResume.Caution(chat, Now, _ => throw new InvalidOperationException("Claude says which are open."));
        Assert.Null(Caution());
        using var me = Process.GetCurrentProcess();
        var (started, folder) = (me.StartTime.ToFileTimeUtc(), Directory.CreateDirectory(Path.Combine(chat.Home.HomeDir!, "sessions")).FullName);
        void Say(string id, int pid, string start) => File.WriteAllText(Path.Combine(folder, "123.json"), $$"""{"pid":{{pid}},"sessionId":"{{id}}","procStart":"{{start}}"}""");
        Say(Id, me.Id, $"{started}");
        Assert.Contains("is open in Claude Code now", Caution());
        // Another program has the number by now.
        Say(Id, me.Id, $"{started - 1}");
        Assert.Null(Caution());
        Say(Id, me.Id, "a new way to write it");
        Assert.NotNull(Caution());
        Say(Id, int.MaxValue, $"{started}");
        Assert.Null(Caution());
        Say(Guid.NewGuid().ToString(), me.Id, $"{started}");
        Assert.Null(Caution());
        File.WriteAllText(Path.Combine(folder, "123.json"), "{ half");
        Assert.Null(Caution());
        // Keys lie beside them. Nobody else can open this one now, so reading it would fail.
        using var key = new FileStream(Path.Combine(folder, "123.abc.key"), FileMode.Create, FileAccess.Write, FileShare.None);
        Assert.Null(Caution());
    }

    [Fact]
    public void AClaudeChatCanBeOpenAsAnotherAccount()
    {
        var (chat, other) = (Made(Provider.Claude), Account(Provider.Claude, "client"));
        bool? Open(params Account[] accounts) => ChatResume.IsOpenInClaude(chat, accounts);
        Directory.CreateDirectory(Path.Combine(chat.Home.HomeDir!, "sessions"));
        // One that never ran in a terminal has no such folder, and that says nothing about a chat of another account.
        Assert.False(Open(chat.Home, other));
        using var me = Process.GetCurrentProcess();
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(other.HomeDir!, "sessions")).FullName, "123.json");
        File.WriteAllText(file, $$"""{"pid":{{me.Id}},"sessionId":"{{Id}}","procStart":"{{me.StartTime.ToFileTimeUtc()}}"}""");
        Assert.True(Open(chat.Home, other));
        Assert.False(Open(chat.Home));
        Assert.Contains("is open in Claude Code now", ChatResume.Caution(chat with { ListedBy = other }, Now, _ => false));
        // It has a chat with this ID itself, so that one is open.
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(other.HomeDir!, "projects", "p")).FullName, $"{Id}.jsonl"), "");
        Assert.False(Open(chat.Home, other));
        File.WriteAllText(file, $$"""{"pid":"?","sessionId":"{{Id}}"}""");
        Assert.False(Open(chat.Home, other));
        Directory.Delete(Path.Combine(other.HomeDir!, "projects"), true);
        Assert.Null(Open(chat.Home, other));
        Assert.Contains("can’t tell", ChatResume.Caution(chat, Now, _ => false, [other]));
    }

    [Fact]
    public void AFileThatIsOlderThanItsProgramIsOfAnEarlierOne()
    {
        var (chat, other) = (Made(Provider.Claude), Account(Provider.Claude, "client"));
        Directory.CreateDirectory(Path.Combine(chat.Home.HomeDir!, "sessions"));
        using var me = Process.GetCurrentProcess();
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(other.HomeDir!, "sessions")).FullName, $"{me.Id}.json");
        File.WriteAllText(file, "{ half");
        Assert.Null(ChatResume.IsOpenInClaude(chat, [other]));
        File.SetLastWriteTimeUtc(file, me.StartTime.ToUniversalTime().AddHours(-1));
        Assert.False(ChatResume.IsOpenInClaude(chat, [other]));
    }

    [Fact]
    public void AnotherAccountContinuesTheRecordWhereItIs()
    {
        var (holder, signer) = (Account(Provider.Claude), Account(Provider.Claude, "client"));
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(holder.HomeDir!, "projects", "p")).FullName, $"{Id}.jsonl");
        File.WriteAllText(file, "");
        Assert.Equal(["--resume", file], ChatResume.FromAnywhere(holder, Id, signer));
        Assert.Throws<GraftException>(() => ChatResume.FromAnywhere(signer, Id, holder));
        Assert.Throws<GraftException>(() => ChatResume.FromAnywhere(Account(Provider.ChatGpt, "a"), Id, Account(Provider.ChatGpt, "b")));
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(signer.HomeDir!, "projects", "p")).FullName, $"{Id}.jsonl"), "");
        Assert.Contains("of its own", Assert.Throws<GraftException>(() => ChatResume.FromAnywhere(holder, Id, signer)).Message);
    }

    [Theory]
    [InlineData(Provider.ChatGpt, "ChatGPT is open")]
    [InlineData(Provider.Antigravity, "Antigravity is open")]
    public void TheOthersAreAskedAboutWhileTheirAppIsOpenOrJustAfterAChange(Provider provider, string open)
    {
        var chat = Made(provider);
        Assert.Null(ChatResume.Caution(chat, Now, _ => false));
        Assert.Contains(open, ChatResume.Caution(chat, Now, a => a == chat.Home));
        Assert.Contains("changed a moment ago", ChatResume.Caution(chat with { Last = Now.AddMinutes(-4) }, Now, _ => false));
        // The file is newer than the last look at it.
        File.WriteAllText(chat.File, "");
        File.SetLastWriteTimeUtc(chat.File, Now.AddMinutes(-1).UtcDateTime);
        Assert.Contains("changed a moment ago", ChatResume.Caution(chat, Now, _ => false));
    }

    [Fact]
    public void AChatInAnotherAccountsAppSaysWhoseLimitsAreUsed()
    {
        var (home, other) = (Account(Provider.Claude), Account(Provider.Claude, "client"));
        void Lists(Account account)
        {
            var folder = Directory.CreateDirectory(Path.Combine(account.DataDir!, "claude-code-sessions", "a", "b")).FullName;
            File.WriteAllText(Path.Combine(folder, "local_1.json"), $$"""{"cliSessionId":"{{Id}}","title":"A title"}""");
        }
        var chat = Made(Provider.Claude);
        Assert.Null(ChatResume.WhoLists([home, other])(chat));
        Lists(other);
        Assert.Equal(other, ChatResume.WhoLists([home, other])(chat));
        Assert.Null(ChatResume.WhoLists([home, other])(chat with { Home = Account(Provider.ChatGpt) }));
        var listed = chat with { ListedBy = other };
        Assert.Contains("“client” lists this conversation, but “work” holds it", ChatResume.Of(listed).Note);
        Assert.Equal(("", null), (ChatResume.Of(chat).Note, ChatResume.Caution(listed, Now, _ => false)));
        // Its own app has it too, so there is nothing to say.
        Lists(home);
        Assert.Null(ChatResume.WhoLists([home, other])(chat));
    }
}
