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

    [Theory]
    [InlineData("Claude", Provider.Claude)]
    [InlineData("codex", Provider.ChatGpt)]
    [InlineData("OPENAI", Provider.ChatGpt)]
    [InlineData("agy", Provider.Antigravity)]
    public void AppsHaveShortNames(string text, Provider provider) => Assert.Equal(provider, Providers.Parse(text));

    [Fact]
    public void AnUnknownAppIsExplained() => Assert.Throws<GraftException>(() => Providers.Parse("other"));
}
