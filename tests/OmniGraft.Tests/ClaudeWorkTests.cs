using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Before all windows of Claude are closed, whatever can't be told has to count as work.</summary>
public sealed class ClaudeWorkTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
    private readonly ScratchFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    private string Home => _temp.At("home");
    private string Window => _temp.At("window");
    private bool IsGoing(DateTimeOffset? started = null) => ClaudeWork.IsGoing([Home], [Window], Now, id => id == 7 ? started ?? Now.AddDays(-1) : null);

    private void Session(string status, double hoursAgo, int pid = 7, object? more = null)
    {
        Directory.CreateDirectory(Path.Combine(Home, "sessions"));
        var about = new Dictionary<string, object?> { ["pid"] = pid, ["status"] = status, ["updatedAt"] = Now.AddHours(-hoursAgo).ToUnixTimeMilliseconds(), ["kind"] = "interactive" };
        if (more is (string name, object value)) about[name] = value;
        File.WriteAllText(Path.Combine(Home, "sessions", $"{Guid.NewGuid()}.json"), JsonSerializer.Serialize(about));
    }

    [Fact]
    public void Nothing_there_is_no_work() => Assert.False(IsGoing());

    [Theory]
    [InlineData("busy", 30, true), InlineData("shell", 30, true), InlineData("waiting", 30, true), InlineData("something new", 30, true)]
    [InlineData("idle", 0.5, true), InlineData("idle", 2, false)]
    public void A_session_counts_until_it_has_been_silent(string status, double hoursAgo, bool isGoing)
    {
        // The process is as old as the session at least.
        Session(status, hoursAgo);
        Assert.Equal(isGoing, IsGoing(Now.AddDays(-3)));
    }

    [Fact]
    public void While_the_windows_close_only_what_works_right_now_counts()
    {
        Session("idle", 0);
        Assert.False(ClaudeWork.IsGoing([Home], [Window], Now, _ => Now.AddDays(-1), closing: true));
        Session("busy", 0);
        Assert.True(ClaudeWork.IsGoing([Home], [Window], Now, _ => Now.AddDays(-1), closing: true));
    }

    [Fact]
    public void While_the_windows_close_a_task_counts_in_those_that_are_still_open()
    {
        Account Of(string name) => new() { Provider = Provider.Claude, Name = name, HomeDir = _temp.At(name, "home"), DataDir = _temp.At(name, "window") };
        Account first = Of("first"), second = Of("second");
        var folder = Path.Combine(second.DataDir!, "local-agent-mode-sessions");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "audit.jsonl"), "");
        Assert.True(ClaudeWork.IsGoing([first, second], DateTimeOffset.Now, [first]));
        Assert.False(ClaudeWork.IsGoing([first, second], DateTimeOffset.Now, [first, second]));
    }

    [Fact]
    public void A_Claude_that_is_in_no_list_is_noticed()
    {
        var app = new Apps.Desktop(@"C:\Made up\claude.exe", null);
        var usual = new Account { Provider = Provider.Claude, Name = Account.DefaultName };
        Running.Entry Of(int id, string arguments) => new(id, app.Exe, $"\"{app.Exe}\" {arguments}");
        Assert.False(Running.HasOther([usual], [Of(1, ""), Of(2, "--type=renderer --user-data-dir=C:\\else")], app));
        Assert.True(Running.HasOther([usual], [Of(1, ""), Of(3, "--user-data-dir=C:\\else")], app));
    }

    [Fact]
    public void What_a_process_left_behind_is_no_work()
    {
        Session("busy", 1, pid: 8);
        Assert.False(IsGoing());
        // Its number belongs to another one by now.
        Session("busy", 5);
        Assert.False(IsGoing(Now.AddHours(-1)));
        Session("busy", 1, more: ("spare", true));
        Session("busy", 1, more: ("kind", "daemon"));
        Session("busy", 1, more: ("pidDomain", "linux"));
        Assert.False(IsGoing(Now.AddHours(-1)));
    }

    [Fact]
    public void A_record_that_cant_be_read_counts_while_it_is_new()
    {
        Directory.CreateDirectory(Path.Combine(Home, "sessions"));
        var file = Path.Combine(Home, "sessions", "a.json");
        File.WriteAllText(file, "{");
        File.SetLastWriteTimeUtc(file, Now.AddHours(-3).UtcDateTime);
        Assert.True(IsGoing());
        File.SetLastWriteTimeUtc(file, Now.AddDays(-3).UtcDateTime);
        Assert.False(IsGoing());
    }

    [Fact]
    public void A_task_of_Cowork_counts_while_it_writes()
    {
        var folder = Path.Combine(Window, "local-agent-mode-sessions", "a", "b", "local_c");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "audit.jsonl");
        File.WriteAllText(file, "");
        File.SetLastWriteTimeUtc(file, Now.AddMinutes(-20).UtcDateTime);
        Assert.True(IsGoing());
        File.SetLastWriteTimeUtc(file, Now.AddHours(-2).UtcDateTime);
        Assert.False(IsGoing());
    }
}
