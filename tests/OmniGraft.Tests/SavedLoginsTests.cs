using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Only made-up sign-ins.
public sealed class SavedLoginsTests : IDisposable
{
    private const string Password = "a made-up phrase 7";
    private readonly ScratchFolder temp = new();
    private readonly AccountStore here, there;
    private readonly string file;
    public SavedLoginsTests() => (here, there, file) = (new(Path.Combine(temp.Root, "here")), new(Path.Combine(temp.Root, "there")), Path.Combine(temp.Root, "my" + AccountFile.Ending));
    public void Dispose() => temp.Dispose();

    private const string OfClaude = """{"claudeAiOauth":{"accessToken":"made-up","refreshToken":"made-up-r","expiresAt":4102444800000},"mcpOAuth":{"other":"stays"}}""";
    private const string OfGrok = """{"https://auth.x.ai::1":{"auth_mode":"oidc","key":"made-up"},"https://evil.example::1":{"auth_mode":"oidc","key":"made-up"}}""";
    private const string OfKimi = """{"access_token":"made-up","refresh_token":"made-up-r"}""";

    private Account Signed(Provider app, string text)
    {
        var its = here.Add(app, "work");
        var place = SavedLogins.PathIn(app, its.HomeDir!)!;
        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
        File.WriteAllText(place, text);
        return its;
    }

    [Fact]
    public void Sign_ins_of_the_commands_move_behind_a_password_and_nothing_else_of_their_files()
    {
        Signed(Provider.Claude, OfClaude);
        Signed(Provider.Grok, OfGrok);
        Signed(Provider.Kimi, OfKimi);
        var saved = AccountFile.Save(here, file, here.Saved(), Password, false, _ => false, []);
        Assert.Equal(3, saved.Logins.Count);
        Assert.All(here.Saved(), a => Assert.True(a.Paused));
        Assert.DoesNotContain("made-up", File.ReadAllText(file));
        var offers = AccountFile.Look(there, file, Password, [], Path.Combine(temp.Root, "switcher"));
        Assert.All(offers, o => Assert.True(o is { HasLogin: true, Kind: OfferKind.New }));
        there.AddAll(offers, true, [], _ => false);
        string Text(Provider app) => File.ReadAllText(SavedLogins.PathIn(app, there.Saved().Single(a => a.Provider == app).HomeDir!)!);
        Assert.Contains("made-up-r", Text(Provider.Claude));
        Assert.DoesNotContain("mcpOAuth", Text(Provider.Claude));
        Assert.DoesNotContain("evil", Text(Provider.Grok));
        Assert.Contains("made-up-r", Text(Provider.Kimi));
        // Here already, with a sign-in that stays.
        Assert.All(AccountFile.Look(there, file, Password, [], Path.Combine(temp.Root, "switcher")), o => Assert.Equal(OfferKind.Known, o.Kind));
        File.Delete(SavedLogins.PathIn(Provider.Kimi, there.Saved().Single(a => a.Provider == Provider.Kimi).HomeDir!)!);
        Assert.Equal(OfferKind.Login, AccountFile.Look(there, file, Password, [], Path.Combine(temp.Root, "switcher")).Single(o => o.App == Provider.Kimi).Kind);
    }

    [Fact]
    public void An_account_in_use_keeps_its_sign_in()
    {
        Signed(Provider.Claude, OfClaude);
        Assert.Throws<GraftException>(() => AccountFile.Save(here, file, here.Saved(), Password, false, _ => true, []));
        Assert.False(here.Saved()[0].Paused);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void What_is_no_sign_in_is_refused()
    {
        Assert.Null(SavedLogins.Part(Provider.Claude, JsonDocument.Parse("""{"claudeAiOauth":{}}""").RootElement));
        Assert.Null(SavedLogins.Part(Provider.Grok, JsonDocument.Parse("""{"https://x.ai.evil.example":{"auth_mode":"oidc","key":"k"}}""").RootElement));
        Assert.Null(SavedLogins.Part(Provider.Kimi, JsonDocument.Parse("[]").RootElement));
        Assert.Null(SavedLogins.FileOf(Provider.Antigravity));
    }

    [Fact]
    public void A_lost_sign_in_comes_back_and_one_that_is_there_is_left_alone()
    {
        var backup = Path.Combine(temp.Root, "sign-ins.bin");
        var (claude, kimi) = (Signed(Provider.Claude, OfClaude), Signed(Provider.Kimi, OfKimi));
        LoginBackup.Save(here.Saved(), backup);
        Assert.DoesNotContain("made-up", File.ReadAllText(backup));
        var (its, other) = (SavedLogins.PathIn(Provider.Claude, claude.HomeDir!)!, SavedLogins.PathIn(Provider.Kimi, kimi.HomeDir!)!);
        File.Delete(its);
        File.WriteAllText(other, OfKimi.Replace("made-up-r", "renewed"));
        // A day later the lost one is still in it.
        LoginBackup.Save(here.Saved(), backup);
        Assert.Contains(LoginBackup.Lost(here.Saved(), backup), a => a.DataDir == claude.DataDir);
        Assert.DoesNotContain(LoginBackup.Lost(here.Saved(), backup), a => a.DataDir == kimi.DataDir);
        Assert.Equal(claude.DataDir, Assert.Single(LoginBackup.PutBack(here.Saved(), backup)).DataDir);
        Assert.Equal((OfClaude, OfKimi.Replace("made-up-r", "renewed")), (File.ReadAllText(its), File.ReadAllText(other)));
        File.WriteAllText(backup, "damaged");
        Assert.ThrowsAny<GraftException>(() => LoginBackup.Lost(here.Saved(), backup));
        // The damaged one stays beside the new one.
        Assert.Equal(2, LoginBackup.Save(here.Saved(), backup));
        Assert.Equal("damaged", File.ReadAllText(Path.Combine(temp.Root, LoginBackup.DamagedName)));
        // One that is held just now isn't taken for damaged.
        using (new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Throws<GraftException>(() => LoginBackup.Save(here.Saved(), backup));
        Assert.Empty(LoginBackup.Lost(here.Saved(), backup));
        // Whoever was removed for good leaves nothing in it.
        LoginBackup.Save([kimi], backup);
        File.Delete(its);
        Assert.DoesNotContain(LoginBackup.Lost(here.Saved(), backup), a => a.DataDir == claude.DataDir);
    }

    [Fact]
    public void A_sign_in_of_ChatGpt_that_another_account_has_by_now_is_never_put_back()
    {
        const string login = """{"tokens":{"id_token":"made.up.id","access_token":"made-up","refresh_token":"made-up-r","account_id":"one"},"last_refresh":"2026-12-20T10:00:00Z"}""";
        var (a, b) = (here.Add(Provider.ChatGpt, "a"), here.Add(Provider.ChatGpt, "b"));
        foreach (var account in new[] { a, b }) Directory.CreateDirectory(account.HomeDir!);
        var (from, to) = (Path.Combine(a.HomeDir!, "auth.json"), Path.Combine(b.HomeDir!, "auth.json"));
        File.WriteAllText(from, login);
        var backup = Path.Combine(temp.Root, "sign-ins.bin");
        Assert.Equal(1, LoginBackup.Save(here.Saved(), backup));
        File.Move(from, to);
        Assert.Empty(LoginBackup.Lost(here.Saved(), backup));
        Assert.Empty(LoginBackup.PutBack(here.Saved(), backup));
        Assert.False(File.Exists(from));
    }
}
