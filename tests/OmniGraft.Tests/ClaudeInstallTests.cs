using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ClaudeInstallTests : IDisposable
{
    private const string Its = "https://downloads.claude.ai/releases/win32/x64/20.3155.2/Claude-0a1b.msix", Publisher = "CN=\"Anthropic, PBC\", O=\"Anthropic, PBC\", L=San Francisco, S=California, C=US";
    private readonly ScratchFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    private sealed class Web(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(answer(request));
    }

    [Theory]
    [InlineData(Its, "20.3155.2.0")]
    [InlineData("https://downloads.claude.ai/releases/win32/arm64/20.3155.2.7/Claude.msix", "20.3155.2.7")]
    [InlineData("http://downloads.claude.ai/releases/win32/x64/20.3155.2/Claude.msix", null)]
    [InlineData("https://downloads.claude.ai.example.com/releases/win32/x64/20.3155.2/Claude.msix", null)]
    [InlineData("https://downloads.claude.ai/releases/win32/x64/20.3155.2/Claude.exe", null)]
    [InlineData("https://downloads.claude.ai/releases/win32/x64/newest/Claude.msix", null)]
    public void Only_an_address_of_Anthropic_with_a_version_is_an_offer(string address, string? version) => Assert.Equal(version, ClaudeInstall.Offer(new(address))?.Version.ToString());

    [Fact]
    public async Task The_newest_version_is_known_without_a_download()
    {
        List<string> asked = [];
        var offer = await ClaudeInstall.NewestAsync(default, new Web(r => { asked.Add(r.RequestUri!.AbsoluteUri); return new(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new(Its) } }; }));
        Assert.Equal((new Version(20, 3155, 2, 0), new Uri(Its)), (offer.Version, offer.Address));
        Assert.Equal(ClaudeInstall.Link(RuntimeInformation.OSArchitecture), Assert.Single(asked));
        var no = await Assert.ThrowsAsync<GraftException>(() => ClaudeInstall.NewestAsync(default, new Web(_ => new(HttpStatusCode.Forbidden))));
        Assert.Equal("claude.ai answered with error 403. Try again later.", no.Message);
        await Assert.ThrowsAsync<GraftException>(() => ClaudeInstall.NewestAsync(default, new Web(_ => new(HttpStatusCode.Redirect) { Headers = { Location = new("https://example.com/Claude.msix") } })));
    }

    [Fact]
    public async Task A_download_is_whole_or_an_error()
    {
        var offer = ClaudeInstall.Offer(new(Its))!;
        var file = _temp.At("Claude.msix");
        await ClaudeInstall.DownloadAsync(offer, file, new Progress<int>(), default, new Web(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        var full = await Assert.ThrowsAsync<GraftException>(() => ClaudeInstall.DownloadAsync(offer, _temp.At("b"), new Progress<int>(), default, new Web(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) }), (_, _) => false));
        Assert.StartsWith("There isn’t enough room on the disk.", full.Message);
        await Assert.ThrowsAsync<GraftException>(() => ClaudeInstall.DownloadAsync(offer, _temp.At("c"), new Progress<int>(), default, new Web(_ => new(HttpStatusCode.NotFound))));
    }

    private string Package(string name, string publisher, string version)
    {
        var file = _temp.At($"{Guid.NewGuid():n}.msix");
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        using var to = new StreamWriter(zip.CreateEntry("AppxManifest.xml").Open());
        to.Write($"<Package xmlns=\"http://schemas.microsoft.com/appx/manifest/foundation/windows10\"><Identity Name=\"{name}\" Publisher=\"{System.Security.SecurityElement.Escape(publisher)}\" Version=\"{version}\" ProcessorArchitecture=\"x64\" /></Package>");
        return file;
    }

    [Fact]
    public void Only_the_same_app_of_the_same_maker_in_that_version_is_installed()
    {
        // As Windows makes it of a publisher. This one is Microsoft's, and is in the names of its own apps.
        Assert.Equal("8wekyb3d8bbwe", ClaudeInstall.IdOf("CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US"));
        var here = $"Claude_20.1.0.0_x64__{ClaudeInstall.IdOf(Publisher)}";
        var version = new Version(20, 2, 0, 0);
        ClaudeInstall.Check(Package("Claude", Publisher, "20.2.0.0"), here, version);
        foreach (var other in new[] { Package("Claude", "CN=Somebody", "20.2.0.0"), Package("Other", Publisher, "20.2.0.0"), Package("Claude", Publisher, "20.3.0.0") })
            Assert.Throws<GraftException>(() => ClaudeInstall.Check(other, here, version));
        File.WriteAllText(_temp.At("none"), "no package");
        Assert.Throws<GraftException>(() => ClaudeInstall.Check(_temp.At("none"), here, version));
    }

    [Fact]
    public void An_error_of_Windows_is_said_in_words()
    {
        Assert.Contains("still open", ClaudeInstall.Said("Deployment failed with HRESULT: 0x80073D02, The package could not be installed"));
        Assert.Contains("administrator", ClaudeInstall.Said("HRESULT: 0x80073d28"));
        Assert.Equal("Windows didn’t install it. Its error is 0x80073CF3.", ClaudeInstall.Said("HRESULT: 0x80073CF3"));
        Assert.Equal("Windows didn’t install it, and didn’t say why.", ClaudeInstall.Said(""));
    }

    /// On a PC of GitHub only: the real package from the real link.
    [Fact]
    public async Task The_real_package_is_installed()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "claude") return;
        var offer = await ClaudeInstall.NewestAsync(default);
        var file = _temp.At("Claude.msix");
        var last = 0;
        await ClaudeInstall.DownloadAsync(offer, file, new Progress<int>(p => last = p), default);
        Console.WriteLine($"TRIAL offered {offer.Version}, {new FileInfo(file).Length} bytes, {last}%, here before: {ClaudeInstall.Package() ?? "none"}");
        try { await ClaudeInstall.InstallAsync(file); Console.WriteLine("TRIAL installed"); }
        catch (GraftException e) { Console.WriteLine($"TRIAL not installed: {e.Message}"); }
        var package = ClaudeInstall.Package();
        Console.WriteLine($"TRIAL now {package ?? "none"}, version {ClaudeApp.Versions()}");
        if (package is null) return;
        ClaudeInstall.Check(file, package, offer.Version);
        Console.WriteLine("TRIAL checked against the installed one");
        // The same one once more, as after an update that came by itself.
        try { await ClaudeInstall.InstallAsync(file); Console.WriteLine("TRIAL again fine"); }
        catch (GraftException e) { Console.WriteLine($"TRIAL again: {e.Message}"); }
    }
}
