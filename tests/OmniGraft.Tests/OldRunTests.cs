using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class OldRunTests : IDisposable
{
    private readonly ScratchFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    private static string Package(string version) => $@"C:\Program Files\WindowsApps\Claude_{version}_x64__pzs8sxrjxfjjc\app\claude.exe";

    [Theory]
    [InlineData("19.9.0.0", "19.10.0.0", "19.9.0 19.10.0")]
    [InlineData("19.9.1.2", "19.10.0.0", "19.9.1.2 19.10.0")]
    [InlineData("19.10.0.0", "19.10.0.0", null)]
    // Windows can still have both, and the list of apps the older one for a moment.
    [InlineData("19.11.0.0", "19.10.0.0", null)]
    public void A_package_tells_its_version_in_its_folder(string runs, string installed, string? expected)
    {
        var old = OldRun.Of(Package(runs), new(Package(installed), "Claude_pzs8sxrjxfjjc!Claude"));
        Assert.Equal(expected, old is null ? null : $"{old.Runs} {old.Installed}");
    }

    [Fact]
    public void The_exe_version_is_compared_with_the_newest_folder_that_has_the_program()
    {
        var old = _temp.File("", "AnthropicClaude", "app-1.2.9", "claude.exe");
        var app = new Apps.Desktop(_temp.File("", "AnthropicClaude", "claude.exe"), null);
        Assert.Null(OldRun.Of(old, app));
        // Its installer is still at it.
        Directory.CreateDirectory(_temp.At("AnthropicClaude", "app-1.2.11"));
        Assert.Null(OldRun.Of(old, app));
        var newer = _temp.File("", "AnthropicClaude", "app-1.2.10", "claude.exe");
        Assert.Equal(new("1.2.9", "1.2.10"), OldRun.Of(old, app));
        Assert.Null(OldRun.Of(newer, app));
    }

    [Fact]
    public void Where_the_folder_says_nothing_neither_does_OmniGraft()
    {
        var exe = _temp.File("", "Programs", "Antigravity", "Antigravity.exe");
        Assert.Null(OldRun.Of(exe, new(exe, null)));
        Assert.Null(OldRun.Of(_temp.At("gone", "claude.exe"), new(_temp.At("gone", "claude.exe"), null)));
        Assert.Null(OldRun.Of(Package("1.0.0.0"), new(@"C:\odd\claude.exe", "Claude_pzs8sxrjxfjjc!Claude")));
    }
}
