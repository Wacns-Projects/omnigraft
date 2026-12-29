using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class CommandNewsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);
    private readonly ScratchFolder _temp = new();
    private readonly List<string> _asked = [];
    private readonly Dictionary<string, string> _says = [];

    public void Dispose() => _temp.Dispose();

    private static CommandCopy Copy(Provider app, CommandSource source, string? version, string file = @"C:\made up\one.exe") => new(app, file, source) { Version = version };

    private async Task<(string Newer, bool Complete)> Look(DateTimeOffset at, params CommandCopy[] copies)
    {
        var (newer, complete) = await CommandNews.NewerAsync(copies, _temp.At("versions.json"), at, address =>
        {
            _asked.Add(address);
            return _says.TryGetValue(address, out var its) ? Task.FromResult(its) : throw new HttpRequestException("no answer");
        });
        return (string.Join(",", newer.Select(n => $"{Path.GetFileName(n.Key)} {n.Value}")), complete);
    }

    [Theory]
    [InlineData("2.1.358\n", "2.1.358")]
    [InlineData("""{"latest":"0.181.0-alpha.2","version":"9.9.9"}""", null)]
    [InlineData("""{"alpha":"0.181.0-alpha.2","latest":"0.180.0"}""", "0.180.0")]
    [InlineData("""{"version":"1.6.5","url":"x","sha512":"y"}""", "1.6.5")]
    [InlineData("""{"assets":[{"name":"a"}],"tag_name":"rust-v0.180.0"}""", "0.180.0")]
    [InlineData("""{"tag_name":7}""", null)]
    [InlineData("[]", null)]
    [InlineData("{", null)]
    [InlineData("", null)]
    [InlineData("<html>Sign in to the network 1.2.3</html>", null)]
    [InlineData("1.2", null)]
    public void Only_a_whole_version_is_taken_from_an_answer(string answer, string? version) => Assert.Equal(version, CommandNews.VersionIn(answer));

    [Theory]
    [InlineData("2.1.10", "2.1.9", true)]
    [InlineData("2.1.9", "2.1.10", false)]
    [InlineData("2.1.9", "2.1.9", false)]
    [InlineData("0.181.0", "0.181.0-alpha.2", true)]
    [InlineData("0.180.0", "0.181.0-alpha.2", false)]
    [InlineData("2.1.9", "nightly", false)]
    [InlineData("2.1.9", null, false)]
    public void A_version_is_compared_by_its_numbers(string its, string? than, bool isNewer) => Assert.Equal(isNewer, CommandNews.IsNewer(its, than));

    [Fact]
    public async Task Each_copy_is_compared_with_what_its_own_update_gets()
    {
        const string npm = "https://registry.npmjs.org/-/package/@anthropic-ai/claude-code/dist-tags", maker = "https://downloads.claude.ai/claude-code-releases/latest";
        (_says[npm], _says[maker]) = ("""{"latest":"2.1.12"}""", "2.1.11");
        var found = await Look(Now, Copy(Provider.Claude, CommandSource.Npm, "2.1.11", @"C:\npm.cmd"), Copy(Provider.Claude, CommandSource.Maker, "2.1.11", @"C:\own.exe"),
            // Nobody can say what these would get, or what they are.
            Copy(Provider.ChatGpt, CommandSource.WinGet, "0.1.0"), Copy(Provider.ChatGpt, CommandSource.App, "0.1.0"), Copy(Provider.Grok, CommandSource.Maker, null));
        Assert.Equal(("npm.cmd 2.1.12", true), found);
        Assert.Equal([npm, maker], _asked);
    }

    [Fact]
    public async Task An_address_is_asked_once_a_day_and_sooner_only_after_no_answer()
    {
        const string address = "https://x.ai/cli/stable";
        var copy = Copy(Provider.Grok, CommandSource.Maker, "1.0.0");
        Assert.Equal(("", false), await Look(Now, copy));
        Assert.Equal(("", false), await Look(Now.AddMinutes(59), copy));
        Assert.Single(_asked);
        _says[address] = "1.0.2";
        Assert.Equal(("one.exe 1.0.2", true), await Look(Now.AddHours(1), copy));
        _says[address] = "1.0.3";
        Assert.Equal(("one.exe 1.0.2", true), await Look(Now.AddHours(24), copy));
        // A copy that was updated meanwhile isn't older any more.
        Assert.Equal(("", true), await Look(Now.AddHours(24), copy with { Version = "1.0.2" }));
        Assert.Equal(2, _asked.Count);
        Assert.Equal(("one.exe 1.0.3", true), await Look(Now.AddHours(25), copy));
        // A clock that was set back.
        await Look(Now.AddYears(-1), copy);
        Assert.Equal(4, _asked.Count);
        File.WriteAllText(_temp.At("versions.json"), "{ damaged");
        Assert.Equal(("one.exe 1.0.3", true), await Look(Now.AddHours(25), copy));
    }

    [Fact]
    public async Task Nothing_is_asked_without_a_copy_to_compare()
    {
        Assert.Equal(("", true), await Look(Now));
        Assert.Empty(_asked);
        Assert.False(File.Exists(_temp.At("versions.json")));
    }

    [Fact]
    public void Every_address_is_among_those_that_OmniGraft_names()
    {
        var hosts = Internet.Places.Single(p => p.Use == InternetUse.Commands).Hosts;
        var asked = Enum.GetValues<Provider>().SelectMany(p => new[] { CommandSource.Maker, CommandSource.Npm }.Select(s => CommandNews.AddressOf(Copy(p, s, "1.0.0")))).OfType<string>().ToList();
        Assert.All(asked, a => Assert.StartsWith("https://", a));
        Assert.Equal(hosts.Order(), asked.Select(a => new Uri(a).Host).Distinct().Order());
    }
}
