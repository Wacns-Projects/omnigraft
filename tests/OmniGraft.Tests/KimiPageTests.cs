using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Kimi's own web page, with a harmless script in its place that speaks as the public source of 2.11.1 does. No Kimi and no browser is started.</summary>
[Collection(ProcessEnvironment.Name)]
public sealed class KimiPageTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly Account moon, side;
    private readonly string script;
    private readonly KimiPages pages;
    private string? busy;
    private readonly List<string> shown = [];
    private static readonly HttpClient Web = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };

    /// Listens as Kimi does, notes how it was started, and ends when it is asked to with the right token.
    private const string StandIn = """
        import http from 'node:http'; import fs from 'node:fs'; import path from 'node:path'; import { spawn } from 'node:child_process';
        const home = process.env.KIMI_CODE_HOME, mode = process.env.STANDIN ?? '', args = process.argv.slice(2);
        const note = (name, text) => fs.writeFileSync(path.join(home, name), text);
        note('started.json', JSON.stringify({ pid: process.pid, args, env: process.env }));
        if (mode === 'old') { console.error("error: unknown option '--json'"); process.exit(1); }
        if (mode === 'fails') { console.error('someone@example.com is wrong'); process.exit(1); }
        if (mode === 'silent') setInterval(() => {}, 1000);
        else if (mode === 'other') { const its = spawn(process.execPath, process.argv.slice(1), { stdio: 'inherit', env: { ...process.env, STANDIN: '' } }); its.on('exit', () => process.exit(0)); }
        else {
          const token = 'made-up-token-' + process.pid + '-abcdefghijk';
          note('token.txt', token);
          const server = http.createServer((q, a) => {
            if (q.method === 'POST' && q.url === '/api/v1/shutdown') {
              if (q.headers.authorization !== 'Bearer ' + token) { a.writeHead(401).end(); return; }
              if (['deaf', 'busy', 'window'].includes(mode)) { a.end('{}'); return; }
              note('asked.txt', 'yes'); a.end('{}'); setTimeout(() => process.exit(0), 50); return;
            }
            a.end('page');
          });
          let port = Number(args[args.indexOf('--port') + 1]);
          server.on('error', () => server.listen(++port, '127.0.0.1'));
          server.on('listening', () => console.log(JSON.stringify({ origin: 'http://127.0.0.1:' + server.address().port, ws_url: 'ws://x', token, kimi_agent_protocol_version: 1 })));
          server.listen(port, mode === 'open' ? '0.0.0.0' : '127.0.0.1');
          if (mode === 'busy') note('child.txt', String(spawn('cmd', ['/d', '/c', 'ping -n 60 127.0.0.1'], { stdio: 'ignore', windowsHide: true }).pid));
          if (mode === 'window') note('child.txt', String(spawn('cmd', ['/d', '/c', 'powershell -NoProfile -Command "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.StartPosition = 0; $f.Left = -20000; $f.ShowInTaskbar = $false; [Windows.Forms.Application]::Run($f)"'], { stdio: 'ignore', windowsVerbatimArguments: true }).pid));
          if (mode === 'child') note('child.txt', String(spawn('ping', ['-n', '60', '127.0.0.1'], { detached: true, stdio: 'ignore', windowsHide: true }).pid));
        }
        """;

    public KimiPageTests()
    {
        store = new(temp.At("store"));
        (moon, side) = (store.Add(Provider.Kimi, "moon"), store.Add(Provider.Kimi, "side"));
        script = temp.File(StandIn, "npm", "node_modules", "@moonshot-ai", "kimi-code", "dist", "main.mjs");
        pages = new(store, () => script, _ => busy) { ToStart = TimeSpan.FromSeconds(30), ToEnd = TimeSpan.FromSeconds(4) };
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("STANDIN", null);
        pages.Dispose();
        temp.Dispose();
    }

    private static void Mode(string mode) => Environment.SetEnvironmentVariable("STANDIN", mode);
    private static string Of(Account account, string name) => File.ReadAllText(Path.Combine(account.HomeDir!, name));
    private static JsonElement Started(Account account) => JsonDocument.Parse(Of(account, "started.json")).RootElement;
    private static int IdOf(Account account) => Started(account).GetProperty("pid").GetInt32();
    private static bool Runs(int id)
    {
        try { using var its = Process.GetProcessById(id); return !its.HasExited; }
        catch (ArgumentException) { return false; }
    }
    private static bool Ends(int id) => SpinWait.SpinUntil(() => !Runs(id), 10_000);

    private async Task<string> Lands(string address)
    {
        using var said = await Web.GetAsync(address);
        Assert.Equal(HttpStatusCode.Found, said.StatusCode);
        Assert.Contains("no-store", said.Headers.CacheControl!.ToString());
        return said.Headers.Location!.OriginalString;
    }

    [Fact]
    public async Task It_starts_on_this_PC_only_and_the_browser_gets_there_without_the_token_in_its_address()
    {
        pages.Open(moon, shown.Add);
        Assert.True(pages.IsOn(moon));
        Assert.False(pages.IsOn(side));
        var token = Of(moon, "token.txt");
        var address = Assert.Single(shown);
        Assert.StartsWith("http://127.0.0.1:", address);
        Assert.DoesNotContain(token, address);
        var to = await Lands(address);
        Assert.EndsWith("/#token=" + token, to);
        Assert.Equal("page", await Web.GetStringAsync(to));
        // It leads there once, so whoever reads the address later finds nothing.
        await Assert.ThrowsAnyAsync<Exception>(async () => (await Web.GetAsync(address)).EnsureSuccessStatusCode());
        var its = Started(moon);
        string[] args = [.. its.GetProperty("args").EnumerateArray().Select(a => a.GetString()!)];
        Assert.Equal(["web", "--json", "--no-open", "--host", "127.0.0.1", "--port"], args[..^1]);
        Assert.Equal(moon.HomeDir, its.GetProperty("env").GetProperty("KIMI_CODE_HOME").GetString());
        // Neither OmniGraft's own files nor what it was started with have it.
        Assert.DoesNotContain(token, its.ToString());
        Assert.All(Directory.EnumerateFiles(store.Root), f => Assert.DoesNotContain(token, File.ReadAllText(f)));
    }

    [Fact]
    public void Opening_it_again_shows_the_same_page()
    {
        pages.Open(moon, shown.Add);
        var first = IdOf(moon);
        pages.Open(moon, shown.Add);
        Assert.Equal(first, IdOf(moon));
        Assert.Equal(2, shown.Distinct().Count());
    }

    [Fact]
    public void Stopping_asks_Kimi_to_end_and_leaves_the_page_of_another_account()
    {
        pages.Open(moon, shown.Add);
        pages.Open(side, shown.Add);
        var (one, two) = (IdOf(moon), IdOf(side));
        Assert.NotEqual(one, two);
        pages.Stop(moon);
        Assert.Equal("yes", Of(moon, "asked.txt"));
        Assert.True(Ends(one));
        Assert.True(Runs(two));
        Assert.Equal((false, true), (pages.IsOn(moon), pages.IsOn(side)));
        // Nothing is left to stop, and that is no fault.
        pages.Stop(moon);
        pages.StopAll();
        Assert.True(Ends(two));
        Assert.Contains("ending", Assert.Throws<GraftException>(() => pages.Open(moon, shown.Add)).Message);
    }

    [Fact]
    public void One_that_does_not_listen_is_ended_and_a_program_opened_from_the_page_stays()
    {
        Mode("deaf");
        pages.Open(moon, shown.Add);
        var its = IdOf(moon);
        pages.Stop(moon);
        Assert.True(Ends(its));
        Mode("child");
        pages.Open(side, shown.Add);
        var child = int.Parse(Of(side, "child.txt"));
        try
        {
            // As when OmniGraft crashes: Windows lets go of what it held.
            pages.LetGo();
            Assert.True(Ends(IdOf(side)));
            Assert.True(Runs(child));
        }
        finally { using var left = Process.GetProcessById(child); left.Kill(); }
    }

    /// Through a shell, as an agent starts something. Node ends only the shell with itself.
    private static int ChildOf(Account account, string name)
    {
        var (shell, child) = (int.Parse(Of(account, "child.txt")), 0);
        Assert.True(SpinWait.SpinUntil(() => (child = new ProgramTable().All().FirstOrDefault(p => p.Parent == shell && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id.Number ?? 0) > 0, 10_000));
        return child;
    }

    [Fact]
    public void An_editor_that_Kimi_opened_is_not_ended_with_it()
    {
        Mode("window");
        pages.Open(moon, shown.Add);
        var child = ChildOf(moon, "powershell");
        try
        {
            Assert.True(SpinWait.SpinUntil(() => new ProgramTable().WithWindow().Contains(child), 120_000));
            pages.Stop(moon);
            Assert.True(Ends(IdOf(moon)));
            Assert.True(Runs(child));
        }
        finally { if (Runs(child)) { using var left = Process.GetProcessById(child); left.Kill(); } }
    }

    [Fact]
    public void What_Kimi_was_running_ends_with_one_that_has_to_be_ended()
    {
        Mode("busy");
        pages.Open(moon, shown.Add);
        var child = ChildOf(moon, "ping");
        try
        {
            Assert.True(Runs(child));
            pages.Stop(moon);
            Assert.True(Ends(IdOf(moon)));
            Assert.True(Ends(child));
        }
        finally { if (Runs(child)) { using var left = Process.GetProcessById(child); left.Kill(); } }
    }

    [Theory]
    [InlineData("plan", "", "Permissions")]
    [InlineData("of a newer version", "", "Permissions")]
    [InlineData("", "--plan", "--plan")]
    [InlineData("", "--model x --PLAN", "--plan")]
    public void An_account_that_may_only_plan_gets_no_page_as_that_could_do_more(string level, string options, string names)
    {
        var starts = new AccountStarts(store.Root);
        starts.Save(moon, new() { Level = level.Length > 0 ? "plan" : "", Options = options });
        var file = Path.Combine(store.Root, "starts.json");
        if (level.Length > 0) File.WriteAllText(file, File.ReadAllText(file).Replace("\"plan\"", $"\"{level}\""));
        Assert.Equal((level, options), (starts.Look(moon).Level, starts.Look(moon).Options));
        var why = Assert.Throws<GraftException>(() => pages.Open(moon, shown.Add)).Message;
        Assert.Contains("Terminal options", why);
        Assert.Contains(names, why);
        // With a way to go on.
        Assert.Contains("open a terminal instead", why);
        Assert.False(File.Exists(Path.Combine(moon.HomeDir!, "started.json")));
        Assert.Empty(shown);
        starts.Save(moon, new() { Options = "--model x" });
        pages.Open(moon, shown.Add);
        // Chosen while it is on, it isn't shown any more either.
        starts.Save(moon, new() { Level = "plan" });
        Assert.Contains("Stop", Assert.Throws<GraftException>(() => pages.Open(moon, shown.Add)).Message);
        Assert.Single(shown);
    }

    [Fact]
    public async Task While_it_starts_nothing_else_starts_as_its_account()
    {
        Mode("silent");
        pages.ToStart = TimeSpan.FromSeconds(6);
        var opens = Task.Run(() => Assert.Throws<GraftException>(() => pages.Open(moon, shown.Add)));
        Assert.True(SpinWait.SpinUntil(() => pages.AnyOn, 5_000));
        Assert.False(pages.IsOn(moon));
        Assert.Contains("just starting", Assert.Throws<GraftException>(() => pages.RefuseIfOn(moon)).Message);
        pages.RefuseIfOn(side);
        await opens;
        pages.RefuseIfOn(moon);
    }

    [Fact]
    public void Whoever_is_refused_because_of_it_hears_the_reason_that_fits()
    {
        pages.Open(moon, shown.Add);
        Assert.Contains("signed out", Assert.Throws<GraftException>(() => pages.RefuseIfOn(moon)).Message);
        Assert.Equal("Kimi's web page of this account is on. Stop it first, then remove the account.",
            Assert.Throws<GraftException>(() => pages.RefuseIfOn(moon, "Stop it first, then remove the account.")).Message);
    }

    [Theory]
    [InlineData("node", true)]
    [InlineData("bun", true)]
    [InlineData("kimi", false)]
    public void A_program_that_Kimi_left_behind_can_be_ended_in_Task_Manager(string name, bool isLeft)
    {
        var why = RunningCommands.Why(moon.HomeDir!, [new(name, [moon.HomeDir!])])!;
        Assert.Contains("web page", why);
        Assert.Equal(isLeft, why.Contains("left over from Kimi") && why.Contains("Task Manager"));
    }

    [Fact]
    public void It_is_not_started_beside_an_open_Kimi_of_the_same_account()
    {
        busy = "Kimi Code runs as this account, such as in a terminal. Close it first.";
        var why = Assert.Throws<GraftException>(() => pages.Open(moon, shown.Add)).Message;
        Assert.StartsWith(busy, why);
        Assert.Contains("signed out", why);
        Assert.False(File.Exists(Path.Combine(moon.HomeDir!, "started.json")));
        busy = null;
        pages.Open(moon, shown.Add);
        // And the other way round.
        Assert.Contains("Stop it first", Assert.Throws<GraftException>(() => pages.RefuseIfOn(moon)).Message);
        pages.RefuseIfOn(side);
    }

    [Fact]
    public void An_open_Kimi_of_an_account_is_found_by_its_folder()
    {
        using var other = new KimiPages(store, () => script) { ToStart = TimeSpan.FromSeconds(30), ToEnd = TimeSpan.FromSeconds(4) };
        pages.Open(moon, shown.Add);
        Assert.Contains("runs as this account", Assert.Throws<GraftException>(() => other.Open(moon, shown.Add)).Message);
        other.Open(side, shown.Add);
        Assert.True(other.IsOn(side));
    }

    [Fact]
    public void Nobody_can_tell_who_uses_the_sign_in_that_is_already_there_so_it_has_no_page_here()
    {
        Assert.False(KimiPages.Fits(Account.Default(Provider.Kimi)));
        Assert.False(KimiPages.Fits(store.Add(Provider.Grok, "g")));
        Assert.True(KimiPages.Fits(moon));
        Assert.Throws<GraftException>(() => pages.Open(Account.Default(Provider.Kimi), shown.Add));
        Assert.Empty(shown);
    }

    [Fact]
    public void A_port_that_is_taken_is_left_alone_and_an_account_keeps_its_own()
    {
        var usual = KimiPages.PortOf(moon.HomeDir!);
        Assert.InRange(usual, 20_000, 39_999);
        Assert.Equal(usual, KimiPages.PortOf(moon.HomeDir!.ToUpperInvariant()));
        using var taken = new TcpListener(IPAddress.Loopback, usual);
        taken.Start();
        pages.Open(moon, shown.Add);
        Assert.Equal("0", Started(moon).GetProperty("args").EnumerateArray().Last().GetString());
        Assert.True(pages.IsOn(moon));
    }

    [Theory]
    [InlineData("old", "too old")]
    [InlineData("fails", "in a terminal")]
    [InlineData("silent", "too long")]
    [InlineData("open", "as expected")]
    [InlineData("other", "as expected")]
    public void What_does_not_start_as_it_should_is_ended_and_said(string mode, string says)
    {
        Mode(mode);
        pages.ToStart = TimeSpan.FromSeconds(mode == "silent" ? 3 : 30);
        var why = Assert.Throws<GraftException>(() => pages.Open(moon, shown.Add)).Message;
        Assert.Contains(says, why);
        Assert.DoesNotContain("example.com", why);
        Assert.DoesNotContain("token", why);
        Assert.False(pages.IsOn(moon));
        Assert.Empty(shown);
        Assert.True(Ends(IdOf(moon)));
    }

    [Fact]
    public void When_Kimi_ends_by_itself_the_page_is_off()
    {
        var changes = 0;
        pages.Changed += () => Interlocked.Increment(ref changes);
        pages.Open(moon, shown.Add);
        var before = changes;
        using (var its = Process.GetProcessById(IdOf(moon))) its.Kill();
        Assert.True(SpinWait.SpinUntil(() => !pages.IsOn(moon) && changes > before, 10_000));
        pages.Open(moon, shown.Add);
        Assert.True(pages.IsOn(moon));
    }

    [Fact]
    public void A_browser_that_does_not_open_is_said_and_the_page_stays()
    {
        Assert.Contains("browser", Assert.Throws<GraftException>(() => pages.Open(moon, _ => throw new System.ComponentModel.Win32Exception(5))).Message);
        Assert.True(pages.IsOn(moon));
    }

    [Theory]
    [InlineData("""{"origin":"http://127.0.0.1:20000","token":"abcdefghijklmnopqrstuvwxyz"}""", 20000)]
    [InlineData("""{"origin":"http://127.0.0.1:20000/","token":"abcdefghijklmnopqrstuvwxyz"}""", 20000)]
    [InlineData("""{"origin":"http://192.168.0.2:20000","token":"abcdefghijklmnopqrstuvwxyz"}""", 0)]
    [InlineData("""{"origin":"https://127.0.0.1:20000","token":"abcdefghijklmnopqrstuvwxyz"}""", 0)]
    [InlineData("""{"origin":"http://127.0.0.1:20000/x","token":"abcdefghijklmnopqrstuvwxyz"}""", 0)]
    [InlineData("""{"origin":"http://127.0.0.1:20000","token":"abc\r\nX-More: 1 defghijklmnop"}""", 0)]
    [InlineData("""{"origin":7,"token":"abcdefghijklmnopqrstuvwxyz"}""", 0)]
    [InlineData("""["x"]""", 0)]
    [InlineData("Kimi server: http://127.0.0.1:20000", 0)]
    public void Only_the_exact_line_of_Kimi_counts(string line, int port) => Assert.Equal(port, KimiPages.Ready(line)?.Port ?? 0);

    [Fact]
    public async Task The_address_for_the_browser_answers_only_to_itself()
    {
        using var its = new OneTimeAddress("http://127.0.0.1:1/#token=x", TimeSpan.FromSeconds(30));
        var root = new Uri(its.Address).GetLeftPart(UriPartial.Authority);
        foreach (var other in new[] { root, root + "/favicon.ico", its.Address + "0" }) Assert.Equal(HttpStatusCode.NotFound, (await Web.GetAsync(other)).StatusCode);
        // A browser can open a connection before it asks for anything.
        using var early = new TcpClient();
        await early.ConnectAsync(IPAddress.Loopback, new Uri(its.Address).Port);
        Assert.Equal("http://127.0.0.1:1/#token=x", await Lands(its.Address));
        using var late = new OneTimeAddress("http://127.0.0.1:1/", TimeSpan.FromMilliseconds(50));
        await Task.Delay(500);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => Web.GetAsync(late.Address));
    }
}
