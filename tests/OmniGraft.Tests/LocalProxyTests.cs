using System.Net;
using System.Net.Sockets;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The proxy of one account: who gets it, and how one is found on this PC.
public sealed class LocalProxyTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    [Fact]
    public void The_app_gets_an_option_the_command_variables_and_others_nothing()
    {
        var store = new AccountStore(temp.At("own"));
        var (work, other, starts) = (store.Add(Provider.Claude, "work"), store.Add(Provider.Claude, "other"), new AccountStarts(store.Root));
        starts.Save(work, new() { Proxy = "127.0.0.1:7890" });
        Assert.Equal("http://127.0.0.1:7890", starts.Look(work).Proxy);
        var plan = new LaunchPlan("made-up.exe", ["--user-data-dir=x"], new Dictionary<string, string?> { ["https_proxy"] = "http://mine:1", ["HTTP_PROXY"] = null });
        var command = LocalProxy.With(plan, work, starts);
        Assert.Equal(("http://mine:1", "http://127.0.0.1:7890"), (command.Environment["HTTPS_PROXY"], command.Environment["HTTP_PROXY"]));
        Assert.Contains("127.0.0.1", command.Environment["NO_PROXY"]);
        Assert.Equal(["--user-data-dir=x", "--proxy-server=http://127.0.0.1:7890"], LocalProxy.WithApp(plan, work, starts).Arguments);
        Assert.Same(plan, LocalProxy.WithApp(plan, other, starts));
        // Taken away, nothing is left of it.
        starts.Save(work, new());
        Assert.Same(plan, LocalProxy.With(plan, work, starts));
    }

    [Theory]
    [InlineData("", true)] [InlineData("127.0.0.1:7890", true)] [InlineData("http://proxy.example.com:8080", true)]
    [InlineData("socks5://127.0.0.1:1080", false)] [InlineData("127.0.0.1", false)] [InlineData("http://me:secret@127.0.0.1:1", false)]
    public void Only_an_http_proxy_without_a_password_fits(string typed, bool fits) => Assert.Equal(fits, LocalProxy.Problem(typed) is null);

    [Fact]
    public async Task A_proxy_is_told_apart_from_a_web_server_and_from_nothing()
    {
        async Task Answer(TcpListener its, string head)
        {
            using var caller = await its.AcceptTcpClientAsync();
            Assert.True(await caller.GetStream().ReadAsync(new byte[200]) > 0);
            await caller.GetStream().WriteAsync(Encoding.ASCII.GetBytes(head + "\r\n\r\n"));
        }
        var all = Enumerable.Range(0, 3).Select(_ => { var its = new TcpListener(IPAddress.Loopback, 0); its.Start(); return its; }).ToList();
        var ports = all.Select(l => ((IPEndPoint)l.LocalEndpoint).Port).ToList();
        all[2].Stop();
        var answers = Task.WhenAll(Answer(all[0], "HTTP/1.1 502 Bad Gateway"), Answer(all[1], "HTTP/1.1 405 Method Not Allowed"));
        try { Assert.Equal([$"http://127.0.0.1:{ports[0]}"], await LocalProxy.FindAsync(ports, default)); await answers; }
        finally { all[0].Stop(); all[1].Stop(); }
    }
}
