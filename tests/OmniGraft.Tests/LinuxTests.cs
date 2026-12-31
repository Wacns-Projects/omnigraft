using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LinuxTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    [Fact]
    public void Linux_is_told_where_the_folder_of_the_account_is_and_nothing_is_copied()
    {
        var its = new Account { Provider = Provider.ChatGpt, Name = "work", DataDir = @"X:\w\data", HomeDir = @"X:\w\home" };
        var plan = Linux.Plan(its, [new("HTTP_PROXY", "http://p"), new("CODEX_HOME", @"X:\other")], "EDITOR:codex_home/u");
        Assert.Equal(["--exec", "bash", "-lic", "codex"], plan.Arguments);
        Assert.Equal((@"X:\w\home", "http://p", "EDITOR:CODEX_HOME/p:HTTP_PROXY"), (plan.Environment["CODEX_HOME"], plan.Environment["HTTP_PROXY"], plan.Environment["WSLENV"]));
        Assert.True(Linux.CanUse(its with { Provider = Provider.Claude }));
        Assert.False(Linux.CanUse(its with { Provider = Provider.Antigravity }));
        Assert.Equal(@"X:\w\home", Assert.Single(RunningCommands.FoldersIn(@"CODEX_HOME=X:\w\home" + "\0OMNIGRAFT_LINUX=1")));
    }

    [Fact]
    public void A_login_file_is_saved_only_when_it_can_be_used_and_is_still_the_one_that_was_shown()
    {
        var its = new Account { Provider = Provider.ChatGpt, Name = "work", DataDir = temp.Folder("data"), HomeDir = temp.Folder("home") };
        Assert.Contains("no login file", Assert.Throws<GraftException>(() => LoginFile.Read(its)).Message);
        const string key = "{\"OPENAI_API_KEY\":\"made-up\"}", other = "{\"OPENAI_API_KEY\":\"made-up-2\"}";
        File.WriteAllText(LoginFile.PathOf(its), key);
        Assert.Equal(key, LoginFile.Read(its));
        Assert.Contains("line 2", LoginFile.Problem("{\n x"));
        Assert.NotNull(LoginFile.Problem("[]"));
        Assert.NotNull(LoginFile.Problem("{\"tokens\":{}}"));
        Assert.Contains("busy", Assert.Throws<GraftException>(() => LoginFile.Save(its, other, key, _ => "busy")).Message);
        Assert.Contains("meanwhile", Assert.Throws<GraftException>(() => LoginFile.Save(its, other, "{}", _ => null)).Message);
        Assert.Equal(key, LoginFile.Read(its));
        LoginFile.Save(its, other, key, _ => null);
        Assert.Equal(other, LoginFile.Read(its));
    }

    [Fact]
    public void A_broken_sandbox_gets_the_setup_that_works_and_two_equal_ones_are_made_anew()
    {
        string Home(string name, string? users)
        {
            var home = temp.Folder(name);
            if (users is null) return home;
            Directory.CreateDirectory(Path.Combine(home, ".sandbox"));
            Directory.CreateDirectory(Path.Combine(home, ".sandbox-secrets"));
            File.WriteAllText(UsersIn(home), users);
            File.WriteAllText(Path.Combine(home, @".sandbox\setup_marker.json"), "{\"version\":1}");
            return home;
        }
        static string UsersIn(string home) => Path.Combine(home, @".sandbox-secrets\sandbox_users.json");
        var (usual, broken) = (Home("usual", "{\"a\":1}"), Home("broken", "not json"));
        // The broken one is newer, and must not win.
        File.SetLastWriteTimeUtc(UsersIn(usual), DateTime.UtcNow.AddDays(-1));
        Assert.False(CodexSandbox.Repair(broken, [usual, broken], null));
        Assert.Equal("{\"a\":1}", File.ReadAllText(UsersIn(broken)));
        Assert.True(CodexSandbox.Repair(broken, [usual, broken], null));
        Assert.All(new[] { usual, broken }, h => Assert.False(File.Exists(UsersIn(h))));
        Assert.Equal("{\"a\":1}", File.ReadAllText(UsersIn(usual) + ".before-repair"));
    }
}
