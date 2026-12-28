using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// <summary>The closer look in the window and `omnigraft limits` say the same about the same past. The command reads it from made-up files as they lie on a disk, the window gets it from its
/// models, and only the texts are of their own.</summary>
public sealed class LimitsAlikeTests : IDisposable
{
    private const string You = "one|YOU@EXAMPLE.COM", Client = "two|YOU@EXAMPLE.COM";
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly DateTimeOffset now = DateTimeOffset.UtcNow;
    public void Dispose() => Files.DeleteTree(root);

    /// The weeks of one entry: 39 percent in as many hours, for 5,000 tokens each. By says who was signed in that week, 0 being the one that runs.
    private sealed record Entry(string Name, string Project, Func<int, string?> By, bool HasReadings = true, string? App = null, bool HasKey = false, bool IsUnread = false);
    private const string Team = "99999999-9999-9999-9999-999999999999", Me = "11111111-1111-1111-1111-111111111111", Other = "22222222-2222-2222-2222-222222222222";

    private List<LimitReading> Read(Entry its, Account account, string? source) => !its.HasReadings ? [] : [.. from week in Enumerable.Range(-6, 7) from hour in Enumerable.Range(0, week == 0 ? 40 : 167)
        let start = now.AddDays(week * 7 - 2) select new LimitReading(start.AddHours(hour), "Weekly", 100 - Math.Min(hour, 39), start.AddDays(7), source, Figures.Mark(account, its.App is null ? its.By(week) : Team), its.App is null ? null : Figures.Mark(account, Usage.Whose(its.App, Team)))];

    private static void Sign(Account account, string? allowance)
    {
        Directory.CreateDirectory(account.HomeDir!);
        if (account.Provider == Provider.Claude)
            File.WriteAllText(Path.Combine(account.HomeDir!, ".credentials.json"), """{"claudeAiOauth":{"accessToken":"made-up","refreshToken":"made-up","expiresAt":4102444800000,"subscriptionType":"pro"}}""");
        else
        {
            var claims = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"email":"you@example.com"}"""));
            File.WriteAllText(Path.Combine(account.HomeDir!, "auth.json"), $$"""{"tokens":{"refresh_token":"made-up","account_id":"{{allowance!.Split('|')[0]}}","id_token":"e30.{{claims}}.s"} }""");
        }
    }

    /// Sealed the way Claude does it, with a made-up key.
    private static void SignApp(Account account, string person)
    {
        byte[] key = RandomNumberGenerator.GetBytes(32), nonce = RandomNumberGenerator.GetBytes(12), tag = new byte[16];
        var plain = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { [$"acct:{person}|client:{Team}:https://api.anthropic.com:user:profile"] = new { token = "made-up-" + person, refreshToken = "r", expiresAt = 4102444800000 } });
        var cipher = new byte[plain.Length];
        using (var gcm = new AesGcm(key, 16)) gcm.Encrypt(nonce, plain, cipher, tag);
        byte[] cache = [.. "v10"u8, .. nonce, .. cipher, .. tag], wrapped = [.. "DPAPI"u8, .. ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser)];
        // Claude Code would have deleted the older ones.
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(account.HomeDir!).FullName, "settings.json"), """{"cleanupPeriodDays":365}""");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(account.DataDir!).FullName, "config.json"), JsonSerializer.Serialize(new Dictionary<string, string> { ["oauth:tokenCacheV2"] = Convert.ToBase64String(cache) }));
        File.WriteAllText(Path.Combine(account.DataDir!, "Local State"), JsonSerializer.Serialize(new { os_crypt = new { encrypted_key = Convert.ToBase64String(wrapped) } }));
    }

    /// As the window of an entry lists the chats of its Code tab.
    private static void List(Account account, string person, string project)
    {
        var folder = Directory.CreateDirectory(Path.Combine(account.DataDir!, "claude-code-sessions", person, Team)).FullName;
        for (var week = -6; week <= 0; week++) File.WriteAllText(Path.Combine(folder, $"local_{project}{week + 9}.json"), $$"""{"cliSessionId":"rollout-{{project}}{{week + 9}}"}""");
    }

    private void Use(Account account, Entry its)
    {
        for (var week = -6; week <= 0; week++)
        {
            var lines = new StringBuilder();
            var isClaude = account.Provider == Provider.Claude;
            if (!isClaude) lines.Append($$"""{"timestamp":"{{now.AddDays(week * 7 - 2):O}}","type":"session_meta","payload":{"cwd":"C:\\work\\{{its.Project}}"} }""").Append('\n');
            for (var hour = 1; hour <= 39; hour++)
            {
                var (at, id) = (now.AddDays(week * 7 - 2).AddHours(hour).AddMinutes(-20), $"{its.Name}-{week}-{hour}");
                lines.Append(isClaude
                    ? $$$$"""{"type":"assistant","entrypoint":"{{{{(its.App is null ? "cli" : "claude-desktop")}}}}","timestamp":"{{{{at:O}}}}","cwd":"C:\\work\\{{{{its.Project}}}}","requestId":"{{{{id}}}}","message":{"id":"{{{{id}}}}","model":"claude-opus-5-6","usage":{"input_tokens":1000,"output_tokens":4000}}}"""
                    : $$$$"""{"timestamp":"{{{{at:O}}}}","type":"token_usage_record","payload":{"response_id":"{{{{id}}}}","model":"gpt-6-sol","usage":{"input_tokens":1000,"cached_input_tokens":0,"cache_write_input_tokens":0,"output_tokens":4000,"reasoning_output_tokens":0,"total_tokens":5000}}}""").Append('\n');
            }
            var folder = Directory.CreateDirectory(Path.Combine(account.HomeDir!, isClaude ? @"projects\made-up" : "sessions")).FullName;
            File.WriteAllText(Path.Combine(folder, $"rollout-{its.Name}{week + 9}.jsonl"), lines.ToString());
        }
    }

    private async Task<(LimitCase Case, LimitFacts Facts, LimitLook Look, LimitFacts Window, LimitAnswer Answer)> Both(Provider app, params Entry[] entries) => await Both(app, null, entries);
    private async Task<(LimitCase Case, LimitFacts Facts, LimitLook Look, LimitFacts Window, LimitAnswer Answer)> Both(Provider app, Action<Entry, Account>? more, params Entry[] entries)
    {
        var (store, source) = (new AccountStore(root), app != Provider.Claude ? null : entries[0].App is null ? LimitSource.Command : LimitSource.App);
        var backend = new FakeBackend();
        var limit = new Limit("Weekly", 61, now.AddDays(5), TimeSpan.FromDays(7));
        var (gate, history, log) = (new ReadGate(root), new LimitHistory(root), new TokenLog(root, store: store));
        foreach (var its in entries)
        {
            var account = store.Add(app, its.Name);
            if (its.App is { } person) SignApp(account, person);
            else if (its.HasKey) File.WriteAllText(Path.Combine(Directory.CreateDirectory(account.HomeDir!).FullName, "auth.json"), """{"OPENAI_API_KEY":"made-up"}""");
            else Sign(account, its.By(0));
            more?.Invoke(its, account);
            if (Read(its, account, source) is { Count: > 0 } readings) history.Add(account, readings);
            Use(account, its);
            if (its.IsUnread) { Directory.CreateDirectory(history.PathOf(account)); backend.UnreadHistories.Add(its.Name); }
            if (its.HasKey) (backend.WithKey, backend.UsageProblems[its.Name]) = (its.Name, new GraftException("An API key has no limits."));
            else LastReading.Save(account, SignIn.Read(account), new([limit]) { Source = source, Who = its.App is null ? null : Figures.Mark(account, Team) }, Usage.ClaudeLoginInUse(account), gate);

            if (its.App is not null) (backend.Source, backend.Organisation, backend.Claudes[its.Name], backend.Sources[its.Name]) = (source, Figures.Mark(backend.Accounts().Single(a => a.Name == entries[0].Name), Team), Usage.ClaudeLoginsOf(account)!, source!);
            else if (app == Provider.Claude) (backend.Claudes[its.Name], backend.Sources[its.Name]) = (new(null, new(null, "made-up")), source!);
            else backend.ChatGpts[its.Name] = its.By(0);
            backend.Limits[its.Name] = [limit];
            var count = log.Update(account);
            (backend.Tokens[its.Name], backend.Whole) = ([.. count.Uses], count.Whole);
            if (more is null) Assert.Equal(39 * 7, backend.Tokens[its.Name].Count);
        }
        foreach (var its in entries) backend.History[its.Name] = Read(its, backend.Accounts().Single(a => a.Name == its.Name), source);

        foreach (var place in (backend.Choices = TokenChoices.Load(root)).Places)
            if (Directory.Exists(place.Folder)) backend.Tokens[place.Name] = [.. log.Update(place.ToAccount()).Uses];
        backend.Owners = ChatOwners.Of(store.Saved());
        var found = Assert.Single(LimitsView.Cases(store, [store.Saved().First(a => a.Name == entries[0].Name)], _ => Assert.Fail("It was read.")));

        var model = new MainModel(backend, () => now);
        await model.LoadAsync();
        await model.RefreshAsync();
        await model.Saved;
        var tokens = model.Tokens();
        await tokens.CountAsync();
        await tokens.Showing;
        tokens.LookAt = tokens.LookChoices.First(c => c.Value.Contains(entries[0].Name) && c.Value.EndsWith("Weekly")).Key;
        await tokens.Looking;
        return (found.Case, found.Facts, tokens.Look!, tokens.Facts!, LimitAnswer.Of(found.Case, found.Facts));
    }

    private static void AssertAlike(LimitFacts command, LimitFacts window)
    {
        static object Shares(LimitFacts f) => string.Join("; ", f.Shares!.Projects.Concat(f.Shares.Chats).OrderBy(t => t.First.Project, StringComparer.Ordinal).ThenBy(t => t.Sum.Total).Select(t => $"{t.Account.Name} {t.First.Project} {t.Share:0.0000} {t.Sum.Total} {t.Sum.Cost:0.0000}"));
        Assert.Equal((command.HasReset, command.Since, command.AreSure, command.LeftOut, command.Doubt, command.Gap), (window.HasReset, window.Since, window.AreSure, window.LeftOut, window.Doubt, window.Gap));
        Assert.Equal(Shares(command), Shares(window));
        Assert.Equal(command.Worth, window.Worth);
        Assert.Equal(command.Past.Windows, window.Past.Windows);
    }

    [Fact]
    public void One_entry_of_one_person_has_the_same_figures() => OnWindowThread(async () =>
    {
        var its = await Both(Provider.ChatGpt, new Entry("mine", "shop", _ => You));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal((LimitDoubt.None, 7, 6), (its.Facts.Doubt, its.Facts.Worth.Worth!.Windows, its.Facts.Past.Windows.Count));
        Assert.Equal(("About 5 K", 5_000L), (its.Look.Tokens, its.Answer.OnePercent!.Tokens));
        Assert.Equal("100%", Assert.Single(its.Look.Projects).Percent);
        Assert.Equal(1, Assert.Single(its.Answer.Counted!.Projects).Share);
    });

    [Fact]
    public void An_entry_that_was_somebody_elses_until_last_month_has_the_same_figures() => OnWindowThread(async () =>
    {
        var its = await Both(Provider.ChatGpt, new Entry("mine", "shop", _ => You), new Entry("laptop", "site", week => week < -3 ? Client : You));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal(["laptop"], its.Answer.CountedWith);
        Assert.Equal((LimitDoubt.None, 2 * 39 * 5_000L), (its.Facts.Doubt, its.Facts.Shares!.Whole.Total));
        // Before, the other entry's tokens were used with another limit.
        Assert.Equal(5_000, its.Facts.Worth.Worth!.LeastTokens, 1.0);
        Assert.Equal(10_000, its.Facts.Worth.Worth.MostTokens, 1.0);
    });

    [Fact]
    public void What_cannot_be_told_has_the_same_reason() => OnWindowThread(async () =>
    {
        var its = await Both(Provider.ChatGpt, new Entry("mine", "shop", _ => You), new Entry("laptop", "site", _ => You, HasReadings: false));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal((LimitDoubt.SomebodyElse, NoWorth.Unsure), (its.Facts.Doubt, its.Facts.Worth.Why));
        Assert.Contains("can’t be told whether", its.Look.WorthNote);
        Assert.Contains("can't be told whether", its.Answer.Why);
        Assert.Contains("Somebody else may have been signed in for a part of it.", its.Look.UsedNote);
        Assert.Contains("Somebody else may have been signed in for a part of it.", its.Answer.Notes);
    });

    [Fact]
    public void Chats_of_claude_count_for_the_window_that_lists_them_wherever_they_lie() => OnWindowThread(async () =>
    {
        // The first entry's folder also holds chats of the second one's window, and the other way round.
        var its = await Both(Provider.Claude, (entry, account) =>
        {
            Use(account, entry with { Name = entry.Name == "work" ? "newer" : "older", Project = "site" });
            List(account, entry.App!, entry.Name);
            List(account, entry.App!, entry.Name == "work" ? "older" : "newer");
        }, new Entry("work", "shop", _ => null, App: Me), new Entry("new", "shop", _ => null, App: Other));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal((true, LimitDoubt.None, 39 * 5_000L, 2 * 39 * 5_000L), (its.Facts.AreSure, its.Facts.Doubt, its.Facts.LeftOut, its.Facts.Shares!.Whole.Total));
        Assert.Equal((10_000.0, 7), (its.Facts.Worth.Worth!.Tokens, its.Facts.Worth.Windows));
        Assert.Contains("tokens are left out, as they were used with another sign-in.", its.Look.UsedNote);
        Assert.Contains("195,000 tokens are left out, as they were used with another sign-in.", its.Answer.Notes);
    });

    [Fact]
    public void A_chat_copied_to_another_account_counts_once_in_both() => OnWindowThread(async () =>
    {
        // The records of the first entry lie at the second one too, and only the first window lists them.
        var first = new Entry("work", "shop", _ => null, App: Me);
        var its = await Both(Provider.Claude, (entry, account) =>
        {
            if (entry.Name == "new") Use(account, first);
            List(account, entry.App!, entry.Name);
        }, first, new Entry("new", "site", _ => null, App: Other));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal((LimitDoubt.None, 39 * 5_000L, 5_000.0), (its.Facts.Doubt, its.Facts.Shares!.Whole.Total, its.Facts.Worth.Worth!.Tokens));
        Assert.Equal("work", Assert.Single(its.Facts.Shares.Chats).Account.Name);
    });

    [Fact]
    public void An_entry_of_somebody_else_takes_nothing_away_in_both() => OnWindowThread(async () =>
    {
        var its = await Both(Provider.ChatGpt, new Entry("mine", "shop", _ => You), new Entry("laptop", "site", _ => Client));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal((LimitDoubt.None, 39 * 5_000L, 5_000.0), (its.Facts.Doubt, its.Facts.Shares!.Whole.Total, its.Facts.Worth.Worth!.Tokens));
    });

    [Fact]
    public void An_entry_with_an_api_key_takes_nothing_away_in_both() => OnWindowThread(async () =>
    {
        var its = await Both(Provider.ChatGpt, new Entry("mine", "shop", _ => You), new Entry("laptop", "site", _ => null, HasReadings: false, HasKey: true));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal((LimitDoubt.None, 39 * 5_000L, 5_000.0), (its.Facts.Doubt, its.Facts.Shares!.Whole.Total, its.Facts.Worth.Worth?.Tokens));
    });

    [Fact]
    public void A_history_beside_it_that_cannot_be_read_is_no_proof_in_both() => OnWindowThread(async () =>
    {
        var its = await Both(Provider.ChatGpt, new Entry("mine", "shop", _ => You), new Entry("laptop", "site", _ => Client, HasReadings: false, IsUnread: true));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal((LimitDoubt.Beside, NoWorth.Unsure), (its.Facts.Doubt, its.Facts.Worth.Why));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_added_folder_is_told_alike(bool isGone) => OnWindowThread(async () =>
    {
        var folder = Path.Combine(root, "old pc", ".codex");
        Use(new() { Provider = Provider.ChatGpt, Name = "old", DataDir = folder, HomeDir = folder }, new Entry("old", "site", _ => You));
        TokenChoices.Change(root, c => c with { Places = [new(Provider.ChatGpt, "old", isGone ? folder + " gone" : folder)] });
        var its = await Both(Provider.ChatGpt, new Entry("mine", "shop", _ => You));
        AssertAlike(its.Facts, its.Window);
        // One that can't be found and was never counted.
        if (isGone) { Assert.Equal((NoWorth.NotCounted, NoWorth.NotCounted), (its.Facts.Gap, its.Facts.Worth.Why)); return; }
        Assert.Equal((LimitDoubt.Beside, 39 * 5_000L, NoWorth.Unsure), (its.Facts.Doubt, its.Facts.Shares!.Whole.Total, its.Facts.Worth.Why));
        Assert.Contains("Some chats of another entry or an added folder may have used this limit too.", its.Look.UsedNote);
    });

    [Fact]
    public void Limits_read_with_claude_code_have_the_same_reason() => OnWindowThread(async () =>
    {
        // The usual Claude entry of the PC that runs this has no part in it.
        var its = await Both(Provider.Claude, new Entry("work", "shop", _ => null));
        AssertAlike(its.Facts, its.Window);
        Assert.Equal((false, NoWorth.Unsure, 6), (its.Facts.AreSure, its.Facts.Worth.Why, its.Facts.Past.Windows.Count));
        Assert.False(its.Answer.EarlierWindows.IsOfOnePerson);
        Assert.EndsWith("so they may be of more than one person.", its.Look.PastNote);
    });
}
