using System.Net;
using System.Text.RegularExpressions;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The page with the limits for devices that were added, and that nobody else sees anything.
public sealed class PhonePageTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private DateTimeOffset now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly PhonePage page;
    private readonly Phones phones;

    public PhonePageTests()
    {
        phones = new(temp.At("own"));
        page = new(temp.At("own"), () => new("DESKTOP", now, [new("claude", "<b>work", "Max", now, [new("Weekly", 19.9, now.AddDays(2))], 0, 0)]), () => now);
    }
    public void Dispose() { page.Dispose(); temp.Dispose(); }

    private (string Status, string More, string Body) Ask(string how, string path, string cookie = "") => page.Answer($"{how} {path} HTTP/1.1\r\nHost: x\r\nUser-Agent: Mozilla (iPhone)\r\n{(cookie.Length > 0 ? $"Cookie: a=b; {cookie}\r\n" : "")}\r\n");
    private string Pair(string link) => Regex.Match(Ask("POST", new Uri(link).AbsolutePath).More, "omnigraft=[0-9A-F]{64}").Value;

    [Fact]
    public void A_link_adds_one_device_which_then_sees_the_limits()
    {
        var added = 0;
        page.Added += () => added++;
        var link = page.Invite("192.168.1.20");
        var path = new Uri(link).AbsolutePath;
        Assert.True(link.Length <= QrCode.Longest);
        // A preview of the link doesn't use it up.
        Assert.StartsWith("200", Ask("GET", path).Status);
        Assert.Empty(phones.Load());
        var cookie = Pair(link);
        Assert.Equal((1, "iPhone"), (added, Assert.Single(phones.Load()).Name));
        Assert.DoesNotContain(cookie[10..], File.ReadAllText(Path.Combine(temp.At("own"), Phones.FileName)), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("403", Ask("POST", path).Status);
        var its = Ask("GET", "/", cookie);
        Assert.StartsWith("200", its.Status);
        Assert.Contains("19 % left", its.Body);
        Assert.Contains("&lt;b&gt;work", its.Body);
        phones.Change(_ => []);
        Assert.StartsWith("403", Ask("GET", "/", cookie).Status);
    }

    [Fact]
    public void Nobody_else_sees_or_changes_anything()
    {
        Assert.StartsWith("403", Ask("POST", "/pair/").Status);
        foreach (var cookie in new[] { "", "omnigraft=", "omnigraft=00" }) Assert.DoesNotContain("work", Ask("GET", "/", cookie).Body);
        var link = page.Invite("10.0.0.2");
        Assert.StartsWith("403", Ask("POST", "/pair/AAAAAAAAAAAAAAAAAAAAAAAA").Status);
        now += TimeSpan.FromMinutes(11);
        Assert.Equal("", Pair(link));
        link = page.Invite("10.0.0.2");
        page.EndInvitation();
        Assert.Equal("", Pair(link));
        Assert.StartsWith("404", Ask("GET", "/other").Status);
        Assert.StartsWith("405", Ask("DELETE", "/").Status);
        Assert.StartsWith("400", page.Answer("words").Status);
    }

    [Theory]
    [InlineData("127.0.0.1", true), InlineData("192.168.4.5", true), InlineData("172.31.0.1", true), InlineData("::ffff:10.1.1.1", true)]
    [InlineData("8.8.8.8", false), InlineData("172.32.0.1", false), InlineData("192.169.0.1", false), InlineData("2001:db8::1", false)]
    public void Only_private_networks_are_answered(string from, bool near) => Assert.Equal(near, PhonePage.IsNear(IPAddress.Parse(from)));

    [Fact]
    public async Task It_answers_on_this_PC_too()
    {
        var port = page.Listen(0);
        using var web = new HttpClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await web.GetAsync($"http://127.0.0.1:{port}/")).StatusCode);
    }
}
