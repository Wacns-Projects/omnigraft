using System.Diagnostics;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LimitCommandTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2030, 5, 14, 10, 0, 0, TimeSpan.FromHours(2));
    private static readonly string Shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    private static readonly string Prompt = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private readonly string folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    private static LimitEvent Event(string account, string limit = "5-hour") => new(LimitEvent.Low, Provider.ChatGpt, account) { Limit = limit, Left = 6.9, Resets = Now };

    [Fact]
    public void What_happened_is_in_the_environment_and_the_arguments_stay_as_typed()
    {
        var start = LimitCommand.Start(Shell, "-File\r\nC:\\my scripts\\a \"b\".ps1\n\n%PATH% & calc", Event("work"));
        Assert.Equal((false, true), (start.UseShellExecute, start.CreateNoWindow));
        Assert.Equal(["-File", "C:\\my scripts\\a \"b\".ps1", "%PATH% & calc"], start.ArgumentList);
        Assert.Equal(("low", "chatgpt", "work", "5-hour", "6", "2030-05-14T08:00:00Z"), (start.Environment["OMNIGRAFT_EVENT"], start.Environment["OMNIGRAFT_APP"],
            start.Environment["OMNIGRAFT_ACCOUNT"], start.Environment["OMNIGRAFT_LIMIT"], start.Environment["OMNIGRAFT_LEFT"], start.Environment["OMNIGRAFT_RESETS"]));
        Assert.False(start.Environment.ContainsKey("OMNIGRAFT_EXPIRES"));
    }

    [Theory]
    [InlineData("a & calc", "a _ calc")]
    [InlineData("a\"|b>c<d^e%f!g", "a__b_c_d_e_f_g")]
    [InlineData("$(x);`y`\r\nz", "__x___y___z")]
    [InlineData("--delete", "delete")]
    [InlineData("Zoë-2 用户", "Zoë-2 用户")]
    public void A_name_holds_nothing_that_a_script_could_run(string name, string expected) =>
        Assert.Equal((expected, expected), (LimitCommand.Variables(Event(name))["OMNIGRAFT_ACCOUNT"], LimitCommand.Variables(Event("a", name))["OMNIGRAFT_LIMIT"]));

    [Fact]
    public void Only_a_real_program_with_its_whole_path_is_taken()
    {
        var batch = Path.Combine(folder, "a.cmd");
        File.WriteAllText(batch, "");
        Assert.Contains("ends in .exe", LimitCommand.Problem(batch));
        Assert.Contains("whole path", LimitCommand.Problem("powershell.exe"));
        Assert.Contains("isn’t there", LimitCommand.Problem(Path.Combine(folder, "gone.exe")));
        Assert.Contains("Choose a program", LimitCommand.Problem(""));
        Assert.Null(LimitCommand.Problem(Shell));
    }

    /// The worst script: it puts the name into a command without quotes.
    [Fact]
    public async Task Even_a_careless_script_runs_no_command_from_a_name()
    {
        var (script, seen, planted) = (Path.Combine(folder, "tell.cmd"), Path.Combine(folder, "seen.txt"), Path.Combine(folder, "planted.txt"));
        File.WriteAllText(script, $"@echo %OMNIGRAFT_ACCOUNT%> \"{seen}\"\r\n@exit 3\r\n");
        Assert.Equal(3, await LimitCommand.RunAsync(Prompt, $"/d\n/c\n{script}", Event($"work & echo x > {planted} &"), default));
        Assert.StartsWith("work _ echo x _", File.ReadAllText(seen));
        Assert.False(File.Exists(planted));
    }

    [Fact]
    public async Task One_that_goes_on_is_left_to_itself()
    {
        var watch = Stopwatch.StartNew();
        Assert.Null(await LimitCommand.RunAsync(Prompt, "/d\n/c\nping -n 31 127.0.0.1 >nul", Event("work"), default, TimeSpan.FromMilliseconds(300)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(25)); // it ends after 30, and a busy PC needs a while to start it
        await Assert.ThrowsAsync<GraftException>(() => LimitCommand.RunAsync("notify.exe", "", Event("work"), default));
    }

    private static Limit Weekly(double left, double days, bool extra = false) => new("Weekly", left, Now.AddDays(days), TimeSpan.FromDays(7), extra);

    [Theory]
    [InlineData(60, 5, true)] // 40% in 2 days, so the rest lasts 3 more
    [InlineData(70, 6.5, false)] // the first hours say little
    [InlineData(85, 6.2, false)] // little is used
    [InlineData(55, 3.8, false)] // it nearly lasts
    [InlineData(80, 2, false)]
    [InlineData(0, 3, false)]
    public void Too_fast_is_told_only_when_it_ends_well_before_the_reset(double left, double days, bool expected) =>
        Assert.Equal(expected, Forecast.IsTooFast(Weekly(left, days), Now));

    [Theory]
    [InlineData(50, 0.9, true)]
    [InlineData(49, 0.9, false)]
    [InlineData(100, 1.1, false)]
    [InlineData(100, -0.1, false)]
    public void Much_left_is_told_on_the_last_day_of_a_week(double left, double days, bool expected) =>
        Assert.Equal(expected, Forecast.IsMuchLeft(Weekly(left, days), Now));

    [Fact]
    public void Much_left_says_nothing_about_short_or_special_limits_or_unknown_windows()
    {
        Assert.False(Forecast.IsMuchLeft(Weekly(100, 0.5, extra: true), Now));
        Assert.False(Forecast.IsMuchLeft(new("5-hour", 100, Now.AddMinutes(20), TimeSpan.FromHours(5)), Now));
        Assert.False(Forecast.IsMuchLeft(new("Daily", 100, Now.AddHours(20), TimeSpan.FromDays(1)), Now));
        Assert.True(Forecast.IsMuchLeft(new("Daily", 100, Now.AddHours(3), TimeSpan.FromDays(1)), Now));
        Assert.False(Forecast.IsMuchLeft(new("Weekly", 100, Now.AddHours(3)), Now) || Forecast.IsTooFast(new("Weekly", 20, null, TimeSpan.FromDays(7)), Now));
    }
}
