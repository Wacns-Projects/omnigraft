using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class AppsTests
{
    [Fact]
    public void ReadsTheProgramAndIdFromAPackage()
    {
        var app = Apps.FromManifest(@"C:\Program Files\WindowsApps\Example_1.0_x64__abc", """
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
              <Applications><Application Id="App" Executable="app/Example.exe" /></Applications>
            </Package>
            """, "Example_abc");
        Assert.Equal(new(@"C:\Program Files\WindowsApps\Example_1.0_x64__abc\app\Example.exe", "Example_abc!App"), app);
    }

    [Theory]
    [InlineData("<Package/>")]
    [InlineData("<Package><Applications><Application Id=\"App\"/></Applications></Package>")]
    [InlineData("<Package><Applications><Application Executable=\"a.exe\"/></Applications></Package>")]
    public void APackageWithoutAProgramIsSkipped(string manifest) =>
        Assert.Null(Apps.FromManifest(@"C:\x", manifest, "Example_abc"));

    [Fact]
    public void ThePackageWithTheHighestVersionGoesFirst() =>
        Assert.Equal(["A_10.0.0.0_x64__b", "A_9.10.0.0_x64__b", "A_9.9.0.0_x64__b", "A_new_x64__b"],
            Apps.NewestFirst(["A_9.9.0.0_x64__b", "A_new_x64__b", "A_10.0.0.0_x64__b", "A_9.10.0.0_x64__b"]));

    [Fact]
    public void APackageCountsOnlyWithItsManifestAndItsProgram()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft").FullName;
        try
        {
            Assert.Null(Apps.InFolder(folder, "Example_abc"));
            File.WriteAllText(Path.Combine(folder, "AppxManifest.xml"), """<Package><Applications><Application Id="App" Executable="app/Example.exe" /></Applications></Package>""");
            Assert.Null(Apps.InFolder(folder, "Example_abc"));
            Directory.CreateDirectory(Path.Combine(folder, "app"));
            File.WriteAllText(Path.Combine(folder, "app", "Example.exe"), "");
            Assert.Equal("Example_abc!App", Apps.InFolder(folder, "Example_abc")?.AppUserModelId);
            File.WriteAllText(Path.Combine(folder, "AppxManifest.xml"), "<Pack");
            Assert.Null(Apps.InFolder(folder, "Example_abc"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AVersionComesFromThePackageOrTheProgram()
    {
        Assert.Equal("1.2.3.0", Apps.VersionOf(@"C:\Program Files\WindowsApps\Example_1.2.3.0_x64__abc\app\Example.exe"));
        Assert.NotNull(Apps.VersionOf(Path.Combine(Environment.SystemDirectory, "cmd.exe")));
        // The link to a packaged program has no version of its own.
        Assert.Null(Apps.VersionOf(@"X:\Microsoft\WindowsApps\Example_abc\example.exe"));
    }

    [Theory]
    [InlineData("Claude", Provider.Claude)]
    [InlineData("codex", Provider.ChatGpt)]
    [InlineData("OPENAI", Provider.ChatGpt)]
    [InlineData("agy", Provider.Antigravity)]
    public void AppsHaveShortNames(string text, Provider provider) => Assert.Equal(provider, Providers.Parse(text));

    [Fact]
    public void AnUnknownAppIsExplained() => Assert.Throws<GraftException>(() => Providers.Parse("other"));
}
