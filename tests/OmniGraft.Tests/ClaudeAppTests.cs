using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class ClaudeAppTests
{
    private const string Installed = "Claude_19.9.1.0_x64__pzs8sxrjxfjjc";

    [Theory]
    [InlineData("19.10.0.0", "Claude_19.10.0.0_x64__pzs8sxrjxfjjc")] // 10 is more than 9.
    [InlineData("19.9.1.1", "Claude_19.9.1.1_x64__pzs8sxrjxfjjc")]
    [InlineData("20.1.0.0", "claude_20.1_X64__pzs8sxrjxfjjc")]
    [InlineData("20.1.0.0", "Claude_19.10.0.0_x64__pzs8sxrjxfjjc", "Claude_20.1.0.0_x64__pzs8sxrjxfjjc", "Claude_19.11.0.0_x64__pzs8sxrjxfjjc")]
    [InlineData(null)]
    [InlineData(null, Installed)]
    [InlineData(null, "Claude_19.9.1_x64__pzs8sxrjxfjjc")] // The same, written shorter.
    [InlineData(null, "Claude_19.8.99999.0_x64__pzs8sxrjxfjjc")]
    [InlineData(null, "Claude_20.1.0.0_arm64__pzs8sxrjxfjjc")]
    [InlineData(null, "Claude_20.1.0.0_x64__someoneelse")]
    [InlineData(null, "Claude_20.1.0.0_x64_en_pzs8sxrjxfjjc")]
    [InlineData(null, "ClaudeCode_20.1.0.0_x64__pzs8sxrjxfjjc")]
    [InlineData(null, "Claude_new_x64__pzs8sxrjxfjjc", "Claude", "")]
    public void TheNewestHigherVersionOfTheSamePackageWaits(string? expected, params string[] names) =>
        Assert.Equal(expected, ClaudeApp.Waiting(Installed, names.Append(Installed), _ => true)?.ToString());

    [Fact]
    public void AVersionWhoseFilesAreGoneDoesNotWait()
    {
        string[] names = ["Claude_21.0.0.0_x64__pzs8sxrjxfjjc", "Claude_20.0.0.0_x64__pzs8sxrjxfjjc"];
        Assert.Null(ClaudeApp.Waiting(Installed, names, _ => false));
        Assert.Equal(new(20, 0, 0, 0), ClaudeApp.Waiting(Installed, names, n => n.Contains("_20.")));
    }

    [Fact]
    public void OnlyHigherVersionsAreLookedForOnTheDisk() =>
        Assert.Null(ClaudeApp.Waiting(Installed, [Installed, "Claude_7.1.0.0_x64__pzs8sxrjxfjjc"], n => throw new InvalidOperationException(n)));

    [Fact]
    public void NothingWaitsWhenTheInstalledVersionIsUnclear() =>
        Assert.Null(ClaudeApp.Waiting("Claude_new_x64__pzs8sxrjxfjjc", ["Claude_20.0.0.0_x64__pzs8sxrjxfjjc"], _ => true));

    [Theory]
    [InlineData("19.56994.1.0", "19.56994.1")]
    [InlineData("19.56994.0.0", "19.56994.0")]
    [InlineData("19.56994.1.2", "19.56994.1.2")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2", "1.2")]
    public void OnlyAFourthNumberThatIsZeroIsLeftOut(string version, string shown) => Assert.Equal(shown, ClaudeVersions.Short(Version.Parse(version)));
}
