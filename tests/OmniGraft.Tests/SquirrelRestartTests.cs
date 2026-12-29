using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The logs are made up, in the form that Squirrel writes.
public sealed class SquirrelRestartTests : IDisposable
{
    private readonly ScratchFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    private static readonly DateTimeOffset At = DateTimeOffset.Now;
    private static ClaudeMain Ran(int id, string version = "1.2.9.0") => new(id, At.AddHours(-1), null) { SetUp = Version.Parse(version) };

    private string Log(int id, string version = "1.2.10", string? folder = null) => $"""
        [29/12/26 09:00:00] info: Program: Starting Squirrel Updater: --processStartAndWait claude.exe
        [29/12/26 09:00:00] info: Program: Want to launch '{folder ?? _temp.Root}\app-{version}\claude.exe'
        [29/12/26 09:00:00] info: Program: About to wait for parent PID {id}
        [29/12/26 09:00:02] info: Program: About to launch: '{folder ?? _temp.Root}\app-{version}\claude.exe': 

        """;

    [Theory]
    [InlineData("Squirrel-ProcessStart.log")]
    [InlineData("Squirrel-ProcessStart.2.log")]
    [InlineData("SquirrelSetup.log")]
    public void Its_log_names_the_program_it_waited_for_and_the_version_it_opened(string file)
    {
        _temp.File(Log(7), "Squirrel-Update.log");
        _temp.File(Log(1234), file);
        Assert.Equal(new(1, 2, 10, 0), SquirrelRestart.To(_temp.Root, Ran(1234), At));
        // Another account that ended at the same time.
        Assert.Null(SquirrelRestart.To(_temp.Root, Ran(123), At));
        // It ran that version already.
        Assert.Null(SquirrelRestart.To(_temp.Root, Ran(1234, "1.2.10.0"), At));
    }

    [Fact]
    public void One_that_ended_before_the_updater_looked_counts_too()
    {
        _temp.File($"11936> 2026-12-29 09:00:00> Program: Parent PID 1234 no longer valid - ignoring\r\n11936> 2026-12-29 09:00:00> Program: About to launch: '{_temp.Root}\\app-1.2.10\\claude.exe': \r\n", "SquirrelSetup.log");
        Assert.Equal(new(1, 2, 10, 0), SquirrelRestart.To(_temp.Root, Ran(1234), At));
    }

    [Fact]
    public void Anything_else_is_no_update()
    {
        Assert.Null(SquirrelRestart.To(_temp.At("gone"), Ran(1234), At));
        // Nothing was opened yet.
        var file = _temp.File(Log(1234)[..Log(1234).IndexOf("[29/12/26 09:00:02]", StringComparison.Ordinal)], "Squirrel-ProcessStart.log");
        Assert.Null(SquirrelRestart.To(_temp.Root, Ran(1234), At));
        File.WriteAllText(file, Log(1234, folder: @"C:\other"));
        Assert.Null(SquirrelRestart.To(_temp.Root, Ran(1234), At));
        // The number was that of another program, days ago.
        File.WriteAllText(file, Log(1234));
        File.SetLastWriteTimeUtc(file, At.UtcDateTime.AddDays(-2));
        Assert.Null(SquirrelRestart.To(_temp.Root, Ran(1234), At));
        File.SetLastWriteTimeUtc(file, At.UtcDateTime);
        Assert.NotNull(SquirrelRestart.To(_temp.Root, Ran(1234), At));
        // A packaged Claude has no such log.
        Assert.Null(SquirrelRestart.To(_temp.Root, new(1234, At, new(1, 0)), At));
    }

    [Fact]
    public void A_long_log_is_read_from_its_end()
    {
        _temp.File(string.Concat(Enumerable.Repeat(Log(1234, "1.2.99"), 400)) + Log(1234), "Squirrel-ProcessStart.log");
        Assert.Equal(new(1, 2, 10, 0), SquirrelRestart.To(_temp.Root, Ran(1234), At));
    }
}
