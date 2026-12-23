using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>None of these starts Linux or asks Windows for it: each says itself what runs.</summary>
public sealed class WslTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-wsl-" + Guid.NewGuid().ToString("N"));
    private const string Folder = @"\\wsl$\og-none\home\me\.claude";
    private int asked;

    public WslTests() => Wsl.RunningForTests.Value = () => { Interlocked.Increment(ref asked); return []; };
    public void Dispose() { Wsl.RunningForTests.Value = null; if (Directory.Exists(root)) Files.DeleteTree(root); }

    [Theory]
    [InlineData(@"\\wsl$\Ubuntu\home\me\.claude", @"\\wsl$\Ubuntu\home\me\.claude")]
    [InlineData(@"\\WSL.localhost\Ubuntu\home\me\.claude\", @"\\wsl$\Ubuntu\home\me\.claude")]
    [InlineData("//wsl.localhost/Ubuntu-24.04/home/Me", @"\\wsl$\Ubuntu-24.04\home\Me")]
    [InlineData(@"\\wsl$\Ubuntu", null)]
    [InlineData(@"\\wsl$\Ubuntu\", null)]
    [InlineData(@"\\wsl$\\home\me", null)]
    [InlineData(@"\\wsl$\Ubuntu\home\..\root", null)]
    [InlineData(@"\\?\UNC\wsl$\Ubuntu\home", null)]
    [InlineData(@"\\server.example.com\Ubuntu\home", null)]
    [InlineData(@"C:\wsl$\Ubuntu\home", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void APathInsideLinuxHasOneForm(string? path, string? stored) => Assert.Equal((stored, stored is not null), (Wsl.Stored(path), Wsl.IsPath(path)));

    [Theory]
    [InlineData("", 0)]
    [InlineData("Ubuntu\r\nDebian\r\n", 2)]
    [InlineData("\uFEFFUbuntu-24.04\n\n", 1)]
    [InlineData("U\0b\0u\0n\0t\0u\0\r\0\n\0D\0e\0b\0i\0a\0n\0\r\0\n\0", 2)]
    public void WhatRunsIsListedByName(string listed, int count)
    {
        var names = Wsl.Names(listed);
        Assert.Equal(count, names.Count);
        // One name can be a part of another.
        Assert.Equal(count == 2, names.Contains("ubuntu"));
    }

    [Fact]
    public void WhileLinuxDoesNotRunNothingInItIsLookedFor()
    {
        Assert.StartsWith("Linux (og-none) isn't running. Start it", Assert.Throws<GraftException>(() => TokenPlaces.Look(Folder)).Message);
        Assert.StartsWith("This folder is on a drive of Windows", Assert.Throws<GraftException>(() => TokenPlaces.Look(@"\\wsl$\og-none\mnt\c\Users\me\.claude")).Message);
        var home = new TokenPlace(Provider.Claude, "me", Folder).ToAccount();
        Assert.True(TokenPlaces.IsGone(home));
        var chat = new Chat(home, "00000000-0000-4000-8000-000000000001", Folder + @"\projects\-home-me\00000000-0000-4000-8000-000000000001.jsonl", "Fix it", "/home/me", DateTimeOffset.UtcNow);
        foreach (var touch in new Action[]
        {
            () => ChatFiles.List(home, default), () => ChatFiles.Read(chat, new Progress<double>(), default), () => ChatFiles.Helpers(chat, [], default),
            () => ChatFiles.Sharing(chat, new HashSet<string>(), default), () => ChatFiles.Step(chat, new(chat.File, 0, 0)),
        })
            Assert.Contains("isn't running", Assert.Throws<IOException>(touch).Message);
        // The others are kept all the same.
        var here = new Account { Provider = Provider.Claude, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(here.HomeDir, "projects", "C--work")).FullName, "00000000-0000-4000-8000-000000000002.jsonl");
        File.WriteAllText(file, "{}\n");
        var kept = new KeptChats(Path.Combine(root, "own"));
        Assert.Matches("isn't running.* 1 other copy was made", Assert.Throws<GraftException>(() => kept.KeepAll([chat, chat with { Home = here, Id = "00000000-0000-4000-8000-000000000002", File = file }], default)).Message);
        Assert.Equal(1, ChatSearch.Find([chat], "fix", _ => { }, new Progress<double>(), default));
        Assert.True(asked >= 9);
        asked = 0;
        Assert.Empty(new AgentWatch().Look([home], default));
        Assert.Equal(0, asked);
    }

    [Fact]
    public void APlaceInsideLinuxIsSavedInItsOneForm()
    {
        Directory.CreateDirectory(root);
        TokenChoices.Change(root, _ => TokenPlaces.With(new(), Provider.Claude, Folder, []));
        var place = Assert.Single(TokenChoices.Load(root).Places);
        Assert.Equal(("me", Folder, "og-none"), (place.Name, place.Folder, TokenPlaces.LinuxOf(place.Folder)));
        Assert.Single(TokenPlaces.Accounts(TokenChoices.Load(root), []));
        Assert.Throws<GraftException>(() => TokenPlaces.With(TokenChoices.Load(root), Provider.Claude, Folder + @"\projects", []));
        // Written by hand in another form, it could be the same as one that is there.
        TokenChoices.Change(root, _ => new() { Places = [new(Provider.Claude, "x", @"\\wsl.localhost\og-none\home\me\.claude")] });
        Assert.Throws<GraftException>(() => TokenChoices.Load(root));
    }

    [Fact]
    public void FilesInLinuxComeLastAndFewAtATime()
    {
        var files = Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? $@"\\wsl$\og-none\home\{i}" : $@"C:\{i}").ToList();
        var (now, most, order, gate) = (0, 0, new List<bool>(), new object());
        Crew.ForEachFile(files, f => f, f =>
        {
            var inLinux = Wsl.IsPath(f);
            lock (gate) { order.Add(inLinux); if (inLinux) most = Math.Max(most, ++now); }
            Thread.Sleep(5);
            if (inLinux) lock (gate) now--;
        }, default);
        Assert.Equal((20, 40), (order.IndexOf(true), order.Count));
        Assert.InRange(most, 1, Crew.MostInLinux);
        Assert.Equal(0, asked);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Crew.ForEachFile(Array.Empty<string>(), f => f, _ => { }, stop.Token));
    }

    [Fact]
    public void APathThatLinuxWroteIsFoundFromWindows()
    {
        Assert.Equal(@"\\wsl$\og-none\home\me\a.jsonl", Wsl.Seen(Folder, "/home/me/a.jsonl"));
        Assert.Equal("/home/me/a.jsonl", Wsl.Seen(@"C:\Users\me\.codex", "/home/me/a.jsonl"));
        Assert.Equal(@"C:\a.jsonl", Wsl.Seen(Folder, @"C:\a.jsonl"));
    }
}
