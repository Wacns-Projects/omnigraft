using System.Diagnostics;
using Microsoft.Win32;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ClaudeStopTests : IDisposable
{
    private readonly ScratchFolder _temp = new();
    private readonly Made _windows = new();
    public void Dispose() => _temp.Dispose();

    /// A made-up Windows. It does what the scripts say, without running them.
    private sealed class Made : IClaudePolicy
    {
        public Dictionary<string, object?>? Pc, Person;
        public string? Asked;
        public bool Agrees = true, Works = true;
        public Action Meanwhile = () => { };
        public IReadOnlyDictionary<string, object?>? OfPc() => Pc;
        public IReadOnlyDictionary<string, object?>? OfPerson() => Person;
        public string PlaceOfPerson => @"Registry::HKEY_USERS\S-1-5-21-1\SOFTWARE\Policies\Claude";
        public Task<int?> RunAsAdministratorAsync(string script)
        {
            Asked = script;
            Meanwhile();
            if (!Agrees) return Task.FromResult<int?>(null);
            if (!Works) return Task.FromResult<int?>(1);
            if (script == ClaudeStop.StopScript(PlaceOfPerson))
            {
                if (Person is { Count: > 0 }) return Task.FromResult<int?>(3);
                (Person ??= [])[ClaudeStop.Value] = 1;
            }
            else
            {
                Person!.Remove(ClaudeStop.Value);
                if (script == ClaudeStop.UndoScript(PlaceOfPerson, true) && Person.Count == 0) Person = null;
            }
            return Task.FromResult<int?>(0);
        }
    }

    private ClaudeStop Stop => new(_windows, _temp.Root);
    private bool HasFile => File.Exists(_temp.At(ClaudeStop.FileName));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Taking_it_back_leaves_what_was_there_before(bool hadPlace)
    {
        if (hadPlace) _windows.Person = [];
        Assert.Equal(ClaudeStopState.Updates, Stop.Look());
        Assert.True(await Stop.StopAsync());
        Assert.Equal(ClaudeStopState.Stopped, Stop.Look());
        Assert.True(await Stop.UndoAsync());
        Assert.Equal((ClaudeStopState.Updates, hadPlace, false), (Stop.Look(), _windows.Person is not null, HasFile));
    }

    [Fact]
    public async Task What_somebody_else_set_is_never_touched()
    {
        async Task Refused()
        {
            Assert.Equal(ClaudeStopState.Managed, Stop.Look());
            await Assert.ThrowsAsync<GraftException>(Stop.StopAsync);
            await Assert.ThrowsAsync<GraftException>(Stop.UndoAsync);
            Assert.Equal((null, false), (_windows.Asked, HasFile));
        }
        _windows.Pc = new() { ["autoUpdaterEnforcementHours"] = 24 };
        await Refused();
        (_windows.Pc, _windows.Person) = (null, new() { ["isLocalDevMcpEnabled"] = 0 });
        await Refused();
        // The same value, but not from here.
        _windows.Person = new() { [ClaudeStop.Value] = 1 };
        await Refused();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_policy_that_comes_while_Windows_asks_is_left_alone(int its)
    {
        _windows.Meanwhile = () => _windows.Person = new() { [ClaudeStop.Value] = its };
        await Assert.ThrowsAsync<GraftException>(Stop.StopAsync);
        Assert.Equal((its, false, ClaudeStopState.Managed), (_windows.Person![ClaudeStop.Value], HasFile, Stop.Look()));
    }

    [Fact]
    public async Task A_no_and_a_failure_change_nothing()
    {
        _windows.Agrees = false;
        Assert.False(await Stop.StopAsync());
        Assert.Equal((ClaudeStopState.Updates, false), (Stop.Look(), HasFile));
        (_windows.Agrees, _windows.Works) = (true, false);
        await Assert.ThrowsAsync<GraftException>(Stop.StopAsync);
        Assert.Equal((ClaudeStopState.Updates, false), (Stop.Look(), HasFile));

        _windows.Works = true;
        Assert.True(await Stop.StopAsync());
        _windows.Agrees = false;
        Assert.False(await Stop.UndoAsync());
        Assert.Equal((ClaudeStopState.Stopped, true), (Stop.Look(), HasFile));
        // It can still be taken back when the PC has got settings of its own.
        (_windows.Agrees, _windows.Pc) = (true, new() { ["disableAutoUpdates"] = 0 });
        Assert.Equal(ClaudeStopState.Overruled, Stop.Look());
        Assert.True(await Stop.UndoAsync());
        Assert.Null(_windows.Person);
    }

    [Fact]
    public async Task Other_values_that_came_later_stay()
    {
        Assert.True(await Stop.StopAsync());
        _windows.Person!["isLocalDevMcpEnabled"] = 0;
        Assert.True(await Stop.UndoAsync());
        Assert.Equal(["isLocalDevMcpEnabled"], _windows.Person!.Keys);
    }

    [Fact]
    public void A_copy_with_its_own_folder_has_no_way_there()
    {
        Assert.Null(ClaudePolicy.For(@"C:\trial"));
        Assert.All(new[] { ClaudeStop.StopScript("P"), ClaudeStop.UndoScript("P", true), ClaudeStop.UndoScript("P", false) }, s => Assert.DoesNotContain("\"", s));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_scripts_do_that_in_a_registry(bool hadPlace)
    {
        // In a place of its own below Software, which nobody but this test uses.
        var name = $@"Software\OmniGraft test {Guid.NewGuid():N}";
        using var parent = Registry.CurrentUser.CreateSubKey(name);
        try
        {
            var place = $@"Registry::HKEY_CURRENT_USER\{name}\Claude";
            object? Value() { using var key = parent.OpenSubKey("Claude"); return key?.GetValue(ClaudeStop.Value); }
            bool IsThere() { using var key = parent.OpenSubKey("Claude"); return key is not null; }
            if (hadPlace) parent.CreateSubKey("Claude").Dispose();
            Assert.Equal(0, Run(ClaudeStop.StopScript(place)));
            Assert.Equal(1, Value());
            // It holds something now.
            Assert.Equal(3, Run(ClaudeStop.StopScript(place)));
            Assert.Equal(0, Run(ClaudeStop.UndoScript(place, !hadPlace)));
            Assert.Equal((null, hadPlace), (Value(), IsThere()));
            using (var key = parent.CreateSubKey("Claude")) { key.SetValue(ClaudeStop.Value, 0); key.SetValue("other", "x"); }
            Assert.Equal(3, Run(ClaudeStop.StopScript(place)));
            Assert.Equal(0, Run(ClaudeStop.UndoScript(place, true)));
            Assert.Equal((0, true), (Value(), IsThere()));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(name); }

        static int Run(string script)
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), $"-NoProfile -NonInteractive -Command \"{script}\"") { CreateNoWindow = true })!;
            Assert.True(process.WaitForExit(60_000));
            return process.ExitCode;
        }
    }

    /// The whole way through Windows, where its PC is thrown away afterwards.
    [Fact]
    public async Task On_GitHubs_PC_Windows_takes_it_and_gives_it_back()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var stop = new ClaudeStop(ClaudePolicy.For(null)!, _temp.Root);
        Assert.Equal(ClaudeStopState.Updates, stop.Look());
        Assert.True(await stop.StopAsync());
        Assert.Equal(ClaudeStopState.Stopped, stop.Look());
        Assert.Equal(1, Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\Policies\Claude", ClaudeStop.Value, null));
        Assert.True(await stop.UndoAsync());
        using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Policies\Claude");
        Assert.Null(key);
    }
}
