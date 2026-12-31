using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SetupShareTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly Account from, to;
    public SetupShareTests()
    {
        store = new(temp.At("own"));
        (from, to) = (store.Add(Provider.Claude, "main"), store.Add(Provider.Claude, "side"));
    }
    public void Dispose() => temp.Dispose();

    private SetupShare Its => new(store.Root, _ => null);
    private static void Write(Account a, string name, string text) { var f = Path.Combine(a.HomeDir!, name); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); }
    private static string? Read(Account a, string name) => Path.Combine(a.HomeDir!, name) is var f && File.Exists(f) ? File.ReadAllText(f) : null;
    private static JsonElement Json(Account a, string name) => JsonDocument.Parse(Read(a, name)!).RootElement;

    [Fact]
    public void An_account_uses_the_setup_of_another_and_gets_its_own_back()
    {
        Write(from, "CLAUDE.md", "theirs");
        Write(from, @"skills\a\SKILL.md", "skill");
        Write(from, "settings.json", """{"model":"x","env":{"ANTHROPIC_API_KEY":"k"},"permissions":{"defaultMode":"bypassPermissions"},"hooks":{"a":1}}""");
        Write(from, ".claude.json", """{"theme":"dark","mcpServers":{"m":{}},"oauthAccount":{"x":1}}""");
        Write(to, "CLAUDE.md", "mine");
        Write(to, @"skills\b\SKILL.md", "own skill");
        Write(to, "settings.json", """{"model":"y","hooks":{"mine":1}}""");
        Write(to, ".claude.json", """{"theme":"light","oauthAccount":{"y":1}}""");
        Its.Follow(to, from, SetupShare.PartsOf(Provider.Claude), store.Saved());
        Assert.Equal(("theirs", "skill", null), (Read(to, "CLAUDE.md"), Read(to, @"skills\a\SKILL.md"), Read(to, @"skills\b\SKILL.md")));
        var settings = Read(to, "settings.json")!;
        Assert.Contains("\"x\"", settings);
        Assert.Contains("mine", settings);
        Assert.DoesNotContain("API_KEY", settings);
        Assert.DoesNotContain("bypass", settings);
        Assert.Equal(("dark", 1), (Json(to, ".claude.json").GetProperty("theme").GetString(), Json(to, ".claude.json").GetProperty("oauthAccount").GetProperty("y").GetInt32()));
        Assert.True(Json(to, ".claude.json").TryGetProperty("mcpServers", out _));
        // The other one can't go in circles.
        Assert.Throws<GraftException>(() => Its.Follow(from, to, SetupParts.Skills, store.Saved()));

        // Fewer parts: the skills come back, and the rest stays shared.
        Its.Follow(to, from, SetupParts.Instructions, store.Saved());
        Assert.Equal(("theirs", null, "own skill"), (Read(to, "CLAUDE.md"), Read(to, @"skills\a\SKILL.md"), Read(to, @"skills\b\SKILL.md")));
        Assert.Equal("y", Json(to, "settings.json").GetProperty("model").GetString());
        Its.Stop(to);
        Assert.Equal("mine", Read(to, "CLAUDE.md"));
        Assert.Null(Its.Of(to, store.Saved()));
        Assert.Equal("theirs", Read(from, "CLAUDE.md"));
    }

    [Fact]
    public void The_usual_account_never_gets_one_and_one_in_use_is_left_alone()
    {
        Assert.False(SetupShare.CanGet(Account.Default(Provider.Claude)));
        Assert.Throws<GraftException>(() => new SetupShare(store.Root, _ => "open").Follow(to, from, SetupParts.Skills, store.Saved()));
        Assert.Null(Its.Of(to, store.Saved()));
    }

    [Fact]
    public void Own_folders_come_back_whole_also_when_the_other_account_is_gone()
    {
        Write(from, @"skills\a\SKILL.md", "skill");
        Write(to, @"skills\.git\HEAD", "history");
        Write(to, @"skills\b\SKILL.md", "own skill");
        Directory.CreateDirectory(Path.Combine(to.HomeDir!, "skills", "empty"));
        Its.Follow(to, from, SetupParts.Skills, store.Saved());
        Assert.Equal("skill", Read(to, @"skills\a\SKILL.md"));
        store.Remove(from, deleteData: false);
        Assert.Null(Its.Of(to, store.Saved())!.Value.From);
        SetupShare.BeforeOpening(store, to);
        Its.Stop(to);
        Assert.Equal((null, "history", "own skill"), (Read(to, @"skills\a\SKILL.md"), Read(to, @"skills\.git\HEAD"), Read(to, @"skills\b\SKILL.md")));
        Assert.True(Directory.Exists(Path.Combine(to.HomeDir!, "skills", "empty")));
    }

    [Fact]
    public void An_account_of_ChatGpt_moves_without_the_note_of_who_uses_it_and_nobody_opens_it_meanwhile()
    {
        var its = store.Add(Provider.ChatGpt, "team");
        Write(its, "auth.json", "{}");
        using (LoginUse.Share(its)) { }
        var place = temp.Folder("other drive");
        var looks = 0;
        AccountPlace.Move(store, its, place, default, _ =>
        {
            if (++looks == 2) Assert.Contains("being moved", AccountPlace.WhyMoving(store.Root, its));
            return null;
        });
        Assert.True(looks > 1);
        Assert.Null(AccountPlace.WhyMoving(store.Root, its));
        Assert.Equal("{}", Read(its, "auth.json"));
        AccountPlace.Move(store, its, null, default, _ => null);
        Assert.Equal("{}", Read(its, "auth.json"));
    }

    [Fact]
    public void What_is_written_while_the_files_move_is_never_lost()
    {
        Write(to, "CLAUDE.md", "mine");
        var place = temp.Folder("other drive");
        var looks = 0;
        var said = Assert.Throws<GraftException>(() => AccountPlace.Move(store, to, place, default, _ => { Write(to, "log.txt", new string('x', ++looks)); return null; })).Message;
        Assert.Contains("keeps writing", said);
        Assert.Null(AccountPlace.Of(store, to));
        Assert.Equal("mine", Read(to, "CLAUDE.md"));
        Assert.False(Directory.Exists(Path.Combine(place, "OmniGraft accounts", "claude", "side")) && Directory.EnumerateFiles(Path.Combine(place, "OmniGraft accounts", "claude", "side"), "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public void The_files_of_an_account_move_away_and_come_back()
    {
        Write(to, "CLAUDE.md", "mine");
        Files.CreateJunction(Path.Combine(to.HomeDir!, "link"), temp.Folder("elsewhere"));
        var place = temp.Folder("other drive");
        Assert.Throws<GraftException>(() => AccountPlace.Move(store, to, place, default, _ => "open"));
        Assert.Throws<GraftException>(() => AccountPlace.Move(store, to, store.Root, default, _ => null));
        AccountPlace.Move(store, to, place, default, _ => null);
        Assert.Equal("mine", Read(to, "CLAUDE.md"));
        Assert.True(File.Exists(Path.Combine(place, "OmniGraft accounts", "claude", "side", "home", "CLAUDE.md")));
        Assert.True(Files.IsLink(Path.Combine(to.HomeDir!, "link")));
        Assert.NotNull(AccountPlace.Of(store, to));
        // It would leave the files there.
        Assert.Throws<GraftException>(() => store.Remove(to, deleteData: true));
        AccountPlace.Move(store, to, null, default, _ => null);
        Assert.Null(AccountPlace.Of(store, to));
        Assert.Equal("mine", Read(to, "CLAUDE.md"));
        Assert.Empty(Directory.GetDirectories(Path.Combine(place, "OmniGraft accounts", "claude")));
    }
}
