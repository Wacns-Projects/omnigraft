using System.Diagnostics;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>With made-up commands that print what Claude Code 2.1.334 and agy 1.5.20 do.</summary>
public sealed class CommandSignInTests : IDisposable
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(60);
    private const string ClaudePage = "https://claude.ai/oauth/authorize?secret", GooglePage = "https://accounts.google.com/o/oauth2/auth?state=secret";
    private readonly string root = Directory.CreateTempSubdirectory("og-command-signin-").FullName;
    private readonly List<SignInStep> steps = [];

    public void Dispose() => Files.DeleteTree(root);
    private Account Of(Provider app) => new() { Provider = app, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Directory.CreateDirectory(Path.Combine(root, "home")).FullName };

    private Task SignIn(Provider app, string script, Account? account = null, TimeSpan? forLink = null, CancellationToken cancel = default) => Usage.SignInByCommandAsync(account ?? Of(app), () =>
    {
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false };
        foreach (var word in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) }) start.ArgumentList.Add(word);
        return start;
    }, s => { lock (steps) steps.Add(s); }, forLink ?? Long, Long, cancel);

    private async Task<string> Refused(Provider app, string script, Account? account = null, TimeSpan? forLink = null) =>
        (await Assert.ThrowsAsync<GraftException>(() => SignIn(app, script, account, forLink))).Message;

    [Fact]
    public async Task Claude_Code_opens_the_page_itself_and_the_sign_in_ends_with_the_command()
    {
        await SignIn(Provider.Claude, $"'Opening browser to sign in…'; 'If the browser didn''t open, visit:'; '{ClaudePage}'; [Console]::Out.Write('Paste code here if prompted > '); exit 0");
        var step = Assert.Single(steps);
        Assert.Equal((ClaudePage, true, null), (step.Link, step.IsOpened, step.Code));
    }

    [Fact]
    public async Task The_page_of_Antigravity_is_opened_from_here_as_agy_may_start_no_program()
    {
        await SignIn(Provider.Antigravity, $"'If the browser doesn''t open automatically, visit:'; '  {GooglePage}'; 'Waiting for sign-in to complete...'; exit 0");
        var step = Assert.Single(steps);
        Assert.Equal((GooglePage, false), (step.Link, step.IsOpened));
    }

    [Fact]
    public async Task What_went_wrong_is_said_without_the_words_of_the_command()
    {
        Assert.Equal("Claude Code didn’t finish the sign-in. Try again, or use a terminal.", await Refused(Provider.Claude, $"'{ClaudePage}'; [Console]::Error.WriteLine('secret'); exit 1"));
        Assert.Equal("Antigravity CLI stopped before the sign-in was finished. Try again, or use a terminal.", await Refused(Provider.Antigravity, "'nothing'; exit 0"));
        steps.Clear();
        Assert.StartsWith("Antigravity CLI gave a link that OmniGraft doesn’t know", await Refused(Provider.Antigravity, "'https://accounts.google.com.example.org/auth'; Start-Sleep 30"));
        Assert.StartsWith("Antigravity CLI gave no page to sign in on.", await Refused(Provider.Antigravity, "Start-Sleep 30", forLink: TimeSpan.FromSeconds(2)));
        Assert.StartsWith("The default account is the one you already use", await Refused(Provider.Claude, "exit 0", new() { Provider = Provider.Claude, Name = Account.DefaultName }));
        Assert.Empty(steps);
    }

    [Fact]
    public async Task Cancelling_ends_the_command()
    {
        using var stop = new CancellationTokenSource();
        var pid = Path.Combine(root, "pid");
        var signIn = SignIn(Provider.Claude, $"[IO.File]::WriteAllText('{pid}', \"$PID\"); '{ClaudePage}'; Start-Sleep 60", cancel: stop.Token);
        for (var i = 0; i < 1200; i++) { lock (steps) if (steps.Count > 0) break; await Task.Delay(50); }
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signIn);
        try { using var process = Process.GetProcessById(int.Parse(File.ReadAllText(pid))); Assert.True(process.WaitForExit(0)); }
        catch (ArgumentException) { }
    }

    [Theory]
    [InlineData(Provider.Claude, "https://claude.com/cai/oauth/authorize", true)]
    [InlineData(Provider.Claude, "http://claude.ai/oauth", false)]
    [InlineData(Provider.Claude, "https://claude.ai.example.org/", false)]
    [InlineData(Provider.Antigravity, "https://claude.ai/oauth", false)]
    [InlineData(Provider.Antigravity, "https://someone@accounts.google.com/", false)]
    public void Only_the_makers_own_page_is_opened(Provider app, string link, bool isTheirs) => Assert.Equal(isTheirs, Usage.SignInPage(app, link) is not null);

    /// Only where the real commands are set up for it and nobody is signed in: a throwaway PC.
    [Fact]
    public async Task The_real_commands_give_a_page()
    {
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_TRIAL") != "signin") return;
        foreach (var app in new[] { Provider.Claude, Provider.Antigravity })
        {
            using var stop = new CancellationTokenSource();
            var before = Process.GetProcesses().Select(p => p.Id).ToHashSet();
            var signIn = Usage.SignInByCommandAsync(new AccountStore(Environment.GetEnvironmentVariable("OMNIGRAFT_HOME")!).Add(app, "trial"), s => { lock (steps) steps.Add(s); }, stop.Token);
            await Task.WhenAny(signIn, Task.Delay(TimeSpan.FromSeconds(15)));
            var began = Process.GetProcesses().Where(p => !before.Contains(p.Id)).Select(p => p.ProcessName).Distinct().Order();
            Console.WriteLine($"TRIAL {app}: ended {signIn.IsCompleted} {signIn.Exception?.InnerException?.Message}, page {steps.LastOrDefault()?.Address}, opened {steps.LastOrDefault()?.IsOpened}, began {string.Join(" ", began)}");
            Assert.False(signIn.IsCompleted);
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signIn);
        }
        Assert.Equal([true, false], steps.Select(s => s.IsOpened));
    }
}
