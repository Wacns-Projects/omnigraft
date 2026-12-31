using System.Net;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class OtherSignInsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("og-other-").FullName;
    private readonly AccountStore store;
    public OtherSignInsTests() => store = new(Path.Combine(root, "omnigraft"));
    public void Dispose() => Directory.Delete(root, true);

    /// A made-up sign-in of Claude Code, with a chat.
    private string Made(string name, string? token = null, int minutes = 60)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(folder, "projects", "p"));
        File.WriteAllText(Path.Combine(folder, "projects", "p", "a.jsonl"), "{}\n");
        File.WriteAllText(Path.Combine(folder, ".credentials.json"), JsonSerializer.Serialize(new
        {
            claudeAiOauth = new { accessToken = token ?? Guid.NewGuid().ToString("N"), refreshToken = "never", expiresAt = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeMilliseconds() },
        }));
        return folder;
    }

    /// Never looks at the sign-in this PC really has.
    private static IReadOnlySet<string> Logins(Account a) => a.IsDefault ? new HashSet<string>() : Usage.ClaudeLogins(a);

    private Account Watch(string folder) => store.Watch(folder, Logins);
    private static string Refused(Action action) => Assert.Throws<GraftException>(action).Message;

    private static List<string> Look(string folder) => new DirectoryInfo(folder).EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Select(f =>
    {
        // Windows doesn't keep the times in a folder's listing up to date.
        f.Refresh();
        return $"{f.FullName}|{f.LastWriteTimeUtc.Ticks}|{(f as FileInfo)?.Length}";
    }).Order().ToList();

    [Fact]
    public async Task Everything_done_with_such_a_folder_leaves_it_as_it_was()
    {
        var folder = Made(".claude-work", "made-up-token");
        // Something that is held open, as an app does.
        using var held = new FileStream(Path.Combine(folder, "lockfile"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var before = Look(folder);
        var account = Watch(folder);
        Assert.Equal(("claude-work", true, true, folder, folder), (account.Name, account.LimitsOnly, account.Imported, account.DataDir, account.HomeDir));
        Assert.Equal(account, Assert.Single(store.Saved()));
        Assert.Contains(store.All(), a => a.LimitsOnly);

        Assert.True(SignIn.Read(account).SignedIn);
        var web = new Web(HttpStatusCode.OK, """{"five_hour":{"utilization":25}}""");
        ReadGate gate = new(store.Root);
        var report = await Usage.ReadAsync(account, gate, new HttpClient(web));
        Assert.Equal((75, "Bearer made-up-token", 1), (Assert.Single(report.Limits).Remaining, web.Authorization, web.Requests));
        // Nor does taking it off and adding it again win a second reading.
        store.Remove(Provider.Claude, "claude-work", deleteData: false);
        await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadAsync(Watch(folder), gate, new HttpClient(web)));
        Assert.Equal(1, web.Requests);
        new TokenLog(store.Root).Update(account);

        Assert.Equal(Account.OnlyRead, Refused(() => Launcher.Prepare(account, root)));
        Assert.Equal(Account.OnlyRead, Refused(() => Launcher.Open(account)));
        Assert.Equal(Account.OnlyRead, Refused(() => Launcher.Run(account, ["--version"])));
        Assert.Equal(Account.OnlyRead, Refused(() => Shortcuts.Create(account, @"C:\x\OmniGraft.exe", root)));
        var menu = Path.Combine(root, "menu");
        Shortcuts.Sync([account], @"C:\x\OmniGraft.exe", menu, _ => null);
        Assert.False(Directory.Exists(menu));
        Assert.Null(Running.Find(account, [new(7, @"C:\apps\claude.exe", $"claude.exe \"--user-data-dir={folder}\"")], new(@"C:\apps\claude.exe", null)));
        Assert.Equal(Account.OnlyRead, Refused(() => store.Remove(Provider.Claude, "claude-work", deleteData: true)));
        Assert.Single(store.Saved());
        store.Remove(Provider.Claude, "claude-work", deleteData: false);
        Assert.Empty(store.Saved());
        Assert.Equal(before, Look(folder));
        Assert.DoesNotContain("made-up-token", string.Concat(Directory.EnumerateFiles(store.Root, "*", SearchOption.AllDirectories).Select(File.ReadAllText)));
    }

    [Fact]
    public void A_folder_or_sign_in_that_is_listed_already_is_refused()
    {
        var folder = Made(".claude-work", "one");
        Watch(folder);
        foreach (var twice in new[] { folder, folder.ToUpperInvariant() + "\\", Made(@".claude-work\backup") })
            Assert.Contains("in the list already", Refused(() => Watch(twice)));
        Assert.Contains("same sign-in as Claude (claude-work)", Refused(() => Watch(Made(".claude-copy", "one"))));
        Assert.Contains("same sign-in as Claude (default)", Refused(() => store.Watch(Made(".claude-usual", "two"), a => new HashSet<string> { a.Name is "claude-usual" or "default" ? "same" : "other" })));
        // The window may not list that one, so it must not be said.
        Assert.Contains("only while the Claude app is installed", Refused(() => store.Watch(Made(".claude-usual", "two"), a => new HashSet<string> { a.Name == "claude-work" ? "other" : "same" })));
        Assert.Contains("keeps its own files there", Refused(() => Watch(Made(@"omnigraft\profiles\claude\old\home"))));
        Assert.StartsWith("Only folders on this PC", Refused(() => Watch(@"\\wsl.localhost\Ubuntu\home\me\.claude")));
        Directory.CreateDirectory(Path.Combine(root, ".codex-work"));
        File.WriteAllText(Path.Combine(root, ".codex-work", "auth.json"), "{}");
        Assert.StartsWith("No sign-in", Refused(() => Watch(Path.Combine(root, ".codex-work"))));
        Assert.StartsWith("No sign-in", Refused(() => Watch(Path.Combine(root, "nowhere"))));
        Assert.Single(store.Saved());
    }

    [Fact]
    public async Task A_folder_of_Codex_tells_what_was_noted_there()
    {
        var folder = Path.Combine(root, ".codex-work");
        Directory.CreateDirectory(Path.Combine(folder, "sessions", "2026", "12", "20"));
        File.WriteAllText(Path.Combine(folder, "auth.json"), """{"tokens":{"refresh_token":"made up"}}""");
        Assert.Equal([folder], OtherSignIns.Find(root, []));
        var account = Watch(folder);
        Assert.Equal((Provider.ChatGpt, true), (account.Provider, account.LimitsOnly));
        await Assert.ThrowsAsync<GraftException>(() => Task.Run(() => Usage.ReadCodexNotes(folder, DateTimeOffset.UtcNow, default)));
        var (now, week) = (DateTimeOffset.Parse("2026-12-20T12:00:00Z"), DateTimeOffset.Parse("2026-12-24T12:00:00Z"));
        File.WriteAllText(Path.Combine(folder, "sessions", "2026", "12", "20", "rollout-1.jsonl"), $$$$"""
            {"timestamp":"2026-12-20T10:00:00Z","type":"event_msg","payload":{"type":"token_count","rate_limits":{"primary":{"used_percent":40,"window_minutes":300,"resets_at":{{{{now.AddHours(-1).ToUnixTimeSeconds()}}}} },"secondary":{"used_percent":70,"window_minutes":10080,"resets_at":{{{{week.ToUnixTimeSeconds()}}}} },"plan_type":"plus"}}}
            {"timestamp":"2026-12-20T10:01:00Z","type":"event_msg","payload":{"type":"token_count","rate_limits":null}}

            """);
        var report = Usage.ReadCodexNotes(folder, now, default);
        Assert.Equal(DateTimeOffset.Parse("2026-12-20T10:00:00Z"), report.AsOf);
        Assert.Equal([100d, 30d], report.Limits.Select(l => l.Remaining));
        Assert.Equal(week, report.Limits[1].Resets);
        // Somebody else signed in there since, so these are not theirs.
        ReadGate gate = new(store.Root, () => now);
        Assert.Null(gate.SignedInSince(account, "one"));
        Assert.Null(gate.SignedInSince(account, "one"));
        Assert.Equal(now, gate.SignedInSince(account, "two"));
        Assert.Throws<GraftException>(() => Usage.ReadCodexNotes(folder, now, default, gate.SignedInSince(account, "two")));
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(store.Root, "checks")).Select(File.ReadAllText), t => t.Contains("two"));
    }

    [Fact]
    public void Only_folders_with_a_sign_in_that_nobody_uses_are_found()
    {
        var used = Made(".claude-used");
        var free = Made(".claude-free");
        Directory.CreateDirectory(Path.Combine(root, ".claude-empty"));
        Made("claude-elsewhere");
        Assert.Equal([free], OtherSignIns.Find(root, [Watch(used)]));
        Assert.Empty(OtherSignIns.Find(Path.Combine(root, "nowhere"), []));
    }

    [Fact]
    public async Task One_sign_in_in_two_folders_is_read_once_a_minute_and_its_wait_holds_for_both()
    {
        var (one, two) = (Watch(Made(".claude-work", "one")), Watch(Made(".claude-play", "two")));
        // What a tool that switches accounts does.
        File.Copy(Path.Combine(two.HomeDir!, ".credentials.json"), Path.Combine(one.HomeDir!, ".credentials.json"), overwrite: true);
        var now = DateTimeOffset.UtcNow;
        ReadGate gate = new(store.Root, () => now);
        var web = new Web(HttpStatusCode.OK, """{"five_hour":{"utilization":25}}""");
        await Usage.ReadAsync(one, gate, new HttpClient(web));
        var refused = await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadAsync(two, gate, new HttpClient(web)));
        Assert.Equal((1, false), (web.Requests, refused.ServiceAsked));
        // That didn't cost the other one its own minute.
        now += TimeSpan.FromMinutes(1);
        await Usage.ReadAsync(two, gate, new HttpClient(web));
        Assert.Equal(2, web.Requests);

        now += TimeSpan.FromMinutes(1);
        var busy = new Web(HttpStatusCode.TooManyRequests, "");
        await Assert.ThrowsAsync<BusyException>(() => Usage.ReadAsync(one, gate, new HttpClient(busy)));
        now += TimeSpan.FromMinutes(4);
        refused = await Assert.ThrowsAsync<TooSoonException>(() => Usage.ReadAsync(two, gate, new HttpClient(web)));
        Assert.Equal((2, true, now.AddMinutes(1)), (web.Requests, refused.ServiceAsked, refused.Until));

        // Another sign-in is free, and files of old ones don't pile up.
        Made(".claude-play", "three");
        string[] Files() => Directory.GetFiles(Path.Combine(store.Root, "checks"), "sign-in-*");
        File.SetLastWriteTimeUtc(Assert.Single(Files()), DateTime.UtcNow.AddDays(-2));
        await Usage.ReadAsync(two, gate, new HttpClient(web));
        Assert.Equal(3, web.Requests);
        Assert.Single(Files());
    }

    [Fact]
    public void Counts_stay_when_the_account_goes_during_its_count_and_the_folder_was_also_added_for_its_chats()
    {
        var folder = Made(".claude-work");
        File.WriteAllText(Path.Combine(folder, "projects", "p", "a.jsonl"),
            """{"type":"assistant","timestamp":"2026-12-01T10:00:00Z","requestId":"r","message":{"id":"m","model":"claude-opus-5-6","usage":{"input_tokens":1,"output_tokens":5}}}""" + "\n");
        TokenChoices.Change(store.Root, now => now with { Places = [new(Provider.Claude, "work", folder)] });
        var account = Watch(folder);
        TokenLog log = new(store.Root, store: store);
        log.Update(account, new During(() => store.Remove(Provider.Claude, account.Name, deleteData: false)));
        Assert.Empty(store.Saved());
        Assert.Single(log.Saved(account).Uses);
    }

    private sealed class During(Action action) : IProgress<double> { public void Report(double value) => action(); }

    [Fact]
    public async Task What_is_wrong_is_said_without_asking_to_open_the_account()
    {
        var folder = Made(".claude-work", minutes: -5);
        var account = Watch(folder);
        ReadGate gate = new(store.Root);
        var web = new Web(HttpStatusCode.Unauthorized, "");
        async Task<string> Problem() => (await Assert.ThrowsAsync<GraftException>(() => Usage.ReadAsync(account, gate, new HttpClient(web)))).Message;
        Assert.Equal("The Claude sign-in in this folder has expired or can't be used to read limits. Use the tool the folder belongs to once, then try again.", await Problem());
        Made(".claude-work");
        Assert.StartsWith("Claude didn't accept the sign-in in this folder.", await Problem());
        File.Delete(Path.Combine(folder, ".credentials.json"));
        Assert.StartsWith("There is no sign-in in this folder now.", await Problem());
        // On a drive that isn't connected, nobody has signed out.
        Directory.Move(folder, Path.Combine(root, "away"));
        Assert.Null(SignIn.Read(account).SignedIn);
        Assert.EndsWith("can't be found now.", await Problem());
        // A list changed by hand must not start another app's command there.
        account = account with { Provider = Provider.Antigravity };
        Assert.StartsWith("Only sign-ins of Claude, Codex and Grok Bot", await Problem());
        Assert.Equal(1, web.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Counts_of_a_folder_that_was_also_added_for_its_chats_stay(bool added)
    {
        var folder = Made(".claude-work");
        File.WriteAllText(Path.Combine(folder, "projects", "p", "a.jsonl"),
            """{"type":"assistant","timestamp":"2026-12-01T10:00:00Z","requestId":"r","message":{"id":"m","model":"claude-opus-5-6","usage":{"input_tokens":1,"output_tokens":5}}}""" + "\n");
        if (added) TokenChoices.Change(store.Root, now => now with { Places = [new(Provider.Claude, "work", folder)] });
        var account = Watch(folder);
        TokenLog log = new(store.Root);
        Assert.Single(log.Update(account).Uses);
        store.Remove(Provider.Claude, account.Name, deleteData: false);
        Assert.Equal(added ? 1 : 0, log.Saved(account).Uses.Count);
    }

    [Fact]
    public async Task The_command_refuses_whatever_would_open_or_change_it()
    {
        var folder = Made(".claude-work");
        Watch(folder);
        var before = Look(folder);
        foreach (var line in new[] { "open claude claude-work", "run claude claude-work --version", "login claude claude-work", "close claude claude-work --quit", "shortcut claude claude-work", "remove claude claude-work --delete-data --yes" })
            Assert.Equal((1, "", Account.OnlyRead), await Command(line));
        var (code, said, _) = await Command("remove claude claude-work");
        Assert.Equal((0, true), (code, said.Contains("stays as it is: " + folder)));
        Assert.Equal(before, Look(folder));

        async Task<(int, string, string)> Command(string line)
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "omnigraft.exe"), line)
            {
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, Environment = { ["OMNIGRAFT_HOME"] = store.Root },
            })!;
            var (said, problem) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            await process.WaitForExitAsync();
            return (process.ExitCode, (await said).Trim(), (await problem).Trim());
        }
    }

    private sealed class Web(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Authorization;
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests++;
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
