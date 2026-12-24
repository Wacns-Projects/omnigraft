using System.Diagnostics;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>With a made-up app server. Codex itself is never asked, because that would start a real sign-in.</summary>
public sealed class CodexSignInTests : IDisposable
{
    private const string Page = "https://auth.openai.com/oauth/authorize?response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A1455%2Fauth%2Fcallback&scope=openid%20email&state=secret-state_-~";
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(60);
    private readonly string root = Directory.CreateTempSubdirectory("og-signin-").FullName;
    private readonly List<SignInStep> steps = [];
    private Account Work => new() { Provider = Provider.ChatGpt, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
    private string InHome(string file) => Path.Combine(root, "home", file);

    public CodexSignInTests() => Directory.CreateDirectory(Path.Combine(root, "home"));
    public void Dispose() => Files.DeleteTree(root);

    /// Writes down what it was asked, in the folder it was given as CODEX_HOME.
    private ProcessStartInfo Server(string begun, string then)
    {
        var start = Usage.CodexStart(Work, "powershell.exe");
        start.ArgumentList.Clear();
        var script = $$$"""
            $home_ = $env:CODEX_HOME
            [IO.File]::WriteAllText("$home_\pid", "$PID")
            function Say($text) { [Console]::Out.WriteLine($text); [Console]::Out.Flush() }
            [void][Console]::In.ReadLine(); Say '{"id":0,"result":{}}'
            [void][Console]::In.ReadLine()
            [IO.File]::WriteAllText("$home_\asked", [Console]::In.ReadLine())
            Say '{{{begun}}}'
            {{{then}}}
            while ($null -ne [Console]::In.ReadLine()) { }
            [IO.File]::WriteAllText("$home_\ended", '')
            """;
        foreach (var word in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) }) start.ArgumentList.Add(word);
        return start;
    }

    private static string Browser(string link = Page) => $$$"""{"id":1,"result":{"type":"chatgpt","loginId":"L1","authUrl":"{{{link}}}"}}""";
    private static string WithCode(string code = "ABCD-12345") => $$$"""{"id":1,"result":{"type":"chatgptDeviceCode","loginId":"L1","verificationUrl":"https://auth.openai.com/codex/device","userCode":"{{{code}}}"}}""";
    private static string Completed(string id = "L1", string success = "true", string error = "null") =>
        $$$"""Say '{"method":"account/login/completed","params":{"loginId":"{{{id}}}","success":{{{success}}},"error":{{{error}}}}}'""";

    private Task SignIn(ProcessStartInfo server, bool withCode = false, Account? account = null, bool isOpen = false, TimeSpan? patience = null, CancellationToken cancel = default) =>
        Usage.SignInToCodexAsync(account ?? Work, () => server, () => isOpen, withCode, s => { lock (steps) steps.Add(s); }, patience ?? Long, cancel, TimeSpan.FromMilliseconds(200));

    private async Task<string> Refused(ProcessStartInfo server, bool withCode = false, Account? account = null, bool isOpen = false, TimeSpan? patience = null) =>
        (await Assert.ThrowsAsync<GraftException>(() => SignIn(server, withCode, account, isOpen, patience))).Message;

    private bool HasEnded()
    {
        try { using var process = Process.GetProcessById(int.Parse(File.ReadAllText(InHome("pid")))); return process.WaitForExit(0); }
        catch (ArgumentException) { return true; }
    }

    [Fact]
    public async Task A_sign_in_ends_when_Codex_says_that_this_one_is_complete()
    {
        await SignIn(Server(Browser(), $"""
            Say 'no JSON'
            Say '{"{\"method\":\"account/updated\",\"params\":{}}"}'
            {Completed("another", "false")}
            [IO.File]::WriteAllText("$home_\auth.json", 'new')
            {Completed()}
            """));
        var step = Assert.Single(steps);
        Assert.Equal((Page, null, "auth.openai.com/oauth/authorize"), (step.Link, step.Code, step.Address));
        Assert.DoesNotContain("secret", $"{step}");
        // In the account's own folder, with only what is documented, and nothing uses the login any more.
        Assert.Contains("\"method\":\"account/login/start\",\"id\":1,\"params\":{\"type\":\"chatgpt\"}", File.ReadAllText(InHome("asked")));
        Assert.True(File.Exists(InHome("ended")) && HasEnded());
        LoginUse.Alone(Work, TimeSpan.Zero)!.Dispose();
    }

    [Fact]
    public async Task A_code_comes_with_its_page()
    {
        await SignIn(Server(WithCode(), Completed()), withCode: true);
        var step = Assert.Single(steps);
        Assert.Equal(("ABCD-12345", "https://auth.openai.com/codex/device", "auth.openai.com/codex/device"), (step.Code, step.Link, step.Address));
        Assert.Contains("{\"type\":\"chatgptDeviceCode\"}", File.ReadAllText(InHome("asked")));
    }

    [Theory]
    [InlineData(false, "or use a code")]
    [InlineData(true, "or sign in with the browser")]
    public async Task Codex_own_words_are_never_shown(bool withCode, string expected)
    {
        var said = await Refused(Server(withCode ? WithCode() : Browser(), Completed(success: "false", error: "\"you@example.com https://auth.openai.com/secret\"")), withCode);
        Assert.Equal($"ChatGPT didn’t finish the sign-in. Try again, {expected}.", said);
        Assert.True(HasEnded());
    }

    [Fact]
    public async Task A_refused_code_says_what_may_be_wrong()
    {
        var said = await Refused(Server("""{"id":1,"error":{"code":-32600,"message":"you@example.com may not"}}""", ""), withCode: true);
        Assert.StartsWith("ChatGPT gave no code.", said);
        Assert.StartsWith("ChatGPT gave no code.", await Refused(Server(WithCode("<b> 1"), ""), withCode: true));
        Assert.Empty(steps);
    }

    [Fact]
    public async Task A_page_of_somebody_else_is_never_handed_on()
    {
        Assert.StartsWith("Codex gave a link that OmniGraft doesn’t know", await Refused(Server(Browser("https://openai.com.example/secret"), "")));
        Assert.Empty(steps);
    }

    [Theory]
    [InlineData("https://chatgpt.com/a", true)]
    [InlineData("https://auth.openai.com/a?b=c%20d", true)]
    [InlineData("http://auth.openai.com/a", false)]
    [InlineData("https://notopenai.com/", false)]
    [InlineData("https://openai.com.example/", false)]
    [InlineData("https://openai.com@example.com/", false)]
    [InlineData("https://you@openai.com/", false)]
    [InlineData("https://openai.com:8443/", false)]
    [InlineData("https://example.com\\.openai.com/", false)]
    [InlineData("file:///C:/openai.com", false)]
    [InlineData("calc.exe", false)]
    public void Only_pages_of_OpenAI_are_known(string link, bool known) => Assert.Equal(known, Usage.PageOf(link) is not null);

    [Fact]
    public async Task A_command_that_stops_or_a_person_who_doesnt_come_is_told()
    {
        Assert.Equal("Codex stopped before the sign-in was finished. Try again.", await Refused(Server(Browser(), "exit 0")));
        Assert.Equal("The sign-in wasn’t finished in time. Try again.", await Refused(Server(Browser(), ""), patience: TimeSpan.FromSeconds(1)));
        Assert.True(HasEnded());
        LoginUse.Alone(Work, TimeSpan.Zero)!.Dispose();
    }

    [Fact]
    public async Task Cancelling_ends_Codex_and_until_then_nobody_else_has_the_login()
    {
        using var cancel = new CancellationTokenSource();
        var signIn = SignIn(Server(Browser(), ""), cancel: cancel.Token);
        for (var i = 0; steps.Count == 0; i++) { Assert.True(i < 6000 && !signIn.IsCompleted); await Task.Delay(10); }
        Assert.Contains("is being changed", Assert.Throws<GraftException>(() => LoginUse.Share(Work)).Message);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signIn);
        Assert.True(HasEnded());
        LoginUse.Share(Work)!.Dispose();
    }

    [Theory]
    [InlineData("daemon.pid")]
    [InlineData("app-server.pid")]
    public async Task While_Codex_runs_in_the_background_nobody_signs_in(string name)
    {
        var codex = Path.Combine(root, "codex.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), codex);
        var file = Path.Combine(Directory.CreateDirectory(InHome("app-server-daemon")).FullName, name);
        // It ends by itself when its input does.
        using var server = Process.Start(new ProcessStartInfo(codex, "/d /k") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            File.WriteAllText(file, $"{{\"pid\":{server.Id}}}");
            var said = await Refused(Server(Browser(), Completed()));
            Assert.Contains("“omnigraft run codex work app-server daemon stop”", said);
            Assert.False(File.Exists(InHome("pid")));
            // A number that was written down long before this one began was another's.
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-1));
            await SignIn(Server(Browser(), Completed()));
            // And one that another program has by now.
            File.WriteAllText(file, $"{{\"pid\":{Environment.ProcessId}}}");
            await SignIn(Server(Browser(), Completed()));
            File.WriteAllText(file, $"{{\"pid\":{server.Id}}}");
        }
        finally
        {
            server.Kill();
            await server.WaitForExitAsync();
        }
        await SignIn(Server(Browser(), Completed()));
    }

    [Fact]
    public async Task Accounts_that_cant_be_signed_in_never_start_Codex()
    {
        var server = Server(Browser(), Completed());
        Assert.Contains("default account", await Refused(server, account: Account.Default(Provider.ChatGpt)));
        Assert.Equal(Account.OnlyRead, await Refused(server, account: Work with { LimitsOnly = true }));
        Assert.Contains("Only ChatGPT", await Refused(server, account: Work with { Provider = Provider.Claude }));
        Assert.Equal("Close “work” first, then sign in.", await Refused(server, isOpen: true));
        using (LoginUse.Share(Work)) Assert.Contains("using the login of “work”", await Refused(server));
        Assert.False(File.Exists(InHome("pid")));
    }
}
