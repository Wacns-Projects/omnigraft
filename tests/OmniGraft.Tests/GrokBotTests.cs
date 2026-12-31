using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>With made-up files, as the ones of other public tools describe them.</summary>
public sealed class GrokBotTests : IDisposable
{
    private const string Who = "grok|user_1.a", Bot = "5f0c1f7e-0000-4000-8000-000000000001", Prefix = "sand.client.slice.account.grok%7Cuser_1.a";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-20T12:00:00Z");
    private readonly string root = Directory.CreateTempSubdirectory("og-grokbot-").FullName;
    private readonly AccountStore store;
    private string Folder => Path.Combine(root, "Grok Bot");
    private string Kept => Path.Combine(Folder, "sand-client-persistence");

    public GrokBotTests()
    {
        store = new(Path.Combine(root, "omnigraft"));
        Directory.CreateDirectory(Kept);
        // The app has files of these names, as that of Claude does.
        File.WriteAllText(Path.Combine(Folder, "config.json"), "{}");
        File.WriteAllText(Path.Combine(Folder, "Local State"), "{}");
        File.WriteAllText(Path.Combine(Kept, "sand-secrets.json"), "never read");
        Put("sand.client.slice.client-meta.account-slot", Who);
    }

    public void Dispose() => Directory.Delete(root, true);

    private void Put(string key, object? value) => File.WriteAllText(Path.Combine(Kept, GrokBot.NameOf(key)), (GrokBot.NameOf(key).EndsWith(".kblob") ? JsonSerializer.Serialize(key) + "\n" : "") + JsonSerializer.Serialize(new { schemaVersion = 1, value }));
    private static long Ms(DateTimeOffset at) => at.ToUnixTimeMilliseconds();
    private void PutWeek(double used = 47.28, DateTimeOffset? resets = null, int? team = null, bool included = true) => Put(Prefix + ".weekly-usage.cache", new
    {
        kind = "present", selectedTeamId = team, expiresAtMs = Ms(Now),
        reading = new { usage = new { percentUsed = used, nextResetMs = Ms(resets ?? Now.AddDays(3)), hasNonZeroIncludedLimit = included, isTeamSeat = false, grokPlanLabel = "Grok Bot Plan" }, readAtMs = Ms(Now.AddHours(-30)) },
    });
    private void PutTalk(string id, params object[] entries) => Put($"{Prefix}.transcript.replicas.{id}", new { entries, precedingTimestampMs = 0 });
    private static object Said(string role, string content, int minute, int seq = 1) => new { kind = "message", id = "m" + minute, role, content, timestampMs = Ms(Now.AddMinutes(minute)), seq };

    [Fact]
    public void Its_names_are_Base32_and_long_ones_a_hash() =>
        Assert.Equal(("onqw4zbomnwgszlooqxhg3djmnss45ljfvwgc6lpov2a.blob", true), (GrokBot.NameOf("sand.client.slice.ui-layout"), GrokBot.NameOf(new string('a', 200)).EndsWith(".kblob")));

    [Fact]
    public async Task Its_folder_is_found_and_shows_the_weekly_limit_with_its_age()
    {
        Assert.Equal([Folder], OtherSignIns.Find(root, [], Folder));
        PutWeek();
        // Somebody else was signed in there before.
        Put("sand.client.slice.account.grok%7Cuser_2.weekly-usage.cache", new { kind = "present" });
        var account = store.Watch(Folder);
        Assert.Equal((Provider.Grok, "grok-bot", true), (account.Provider, account.Name, account.LimitsOnly));
        Assert.Empty(OtherSignIns.Find(root, [account], Folder));
        Assert.Contains("already in the list", Assert.Throws<GraftException>(() => store.Watch(Folder)).Message);
        Assert.Equal((true, (string?)null), (SignIn.Read(account).SignedIn, SignIn.Read(account).Email));

        var report = await Usage.ReadAsync(account, new(store.Root, () => Now), new HttpClient());
        var limit = Assert.Single(report.Limits);
        Assert.Equal(("Weekly", 52.72, Now.AddDays(3), "Grok Bot", Now.AddHours(-30)), (limit.Name, Math.Round(limit.Remaining, 2), limit.Resets, report.Plan, report.AsOf));
        Assert.Equal(Account.OnlyRead, Assert.Throws<GraftException>(() => Launcher.Run(account, [])).Message);
    }

    [Fact]
    public void What_does_not_say_what_is_left_now_is_not_shown()
    {
        string Why() => Assert.Throws<NotNotedException>(() => GrokBot.Limits(Folder, Now)).Message;
        Assert.StartsWith("Grok Bot hasn't written", Why());
        PutWeek(resets: Now);
        Assert.StartsWith("The limit has reset", Why());
        PutWeek(team: 7);
        Assert.StartsWith("Grok Bot is set to a team", Why());
        PutWeek(included: false);
        Assert.Contains("no weekly limit", Why());
        PutWeek(used: 130);
        Assert.Equal(0, Assert.Single(GrokBot.Limits(Folder, Now).Limits).Remaining);
        File.WriteAllText(Path.Combine(Kept, GrokBot.NameOf(Prefix + ".weekly-usage.cache")), "{\"sch");
        Assert.Contains("couldn't be read", Assert.Throws<GraftException>(() => GrokBot.Limits(Folder, Now)).Message);
        Put("sand.client.slice.client-meta.account-slot", null);
        Assert.False(SignIn.Read(store.Watch(Folder)).SignedIn);
    }

    [Fact]
    public void Conversations_show_what_was_said_and_never_a_secret()
    {
        Put(Prefix + ".roster.last-roster", new { rows = new[] { new { id = Bot, name = "Garden helper", createdAt = Ms(Now.AddDays(-9)) } } });
        PutTalk(Bot, Said("user", "When do I plant beans?", 1, seq: 41), new { kind = "send-message", message = new { type = "text", content = "In May." }, timestampMs = Ms(Now.AddMinutes(2)), seq = 42 },
            new { kind = "send-message", message = new { type = "secret-request", label = "Shop password", value = "hush" }, secretProvided = "hush" },
            new { kind = "user-attachment", file_name = "beans.png" }, new { kind = "message", role = "user", content = "Rain tomorrow", fromAgent = "weather" },
            new { kind = "event", @event = new { type = "automation-changed", automationName = "Water at 7" } }, new { kind = "later", text = "unknown" });
        PutTalk("no-name", Said("user", "Hello there", 5));
        PutTalk("empty");
        Put("sand.client.slice.account.grok%7Cuser_2.transcript.replicas.theirs", new { entries = new[] { Said("user", "Not yours", 9) } });
        File.WriteAllText(Path.Combine(Kept, GrokBot.NameOf($"{Prefix}.transcript.replicas.broken")), "{");
        var list = ChatFiles.List(store.Watch(Folder), default);
        Assert.Equal(["Hello there", "Garden helper"], list.Chats.Select(c => c.Title));
        Assert.Equal(1, list.Unreadable);
        var chat = list.Chats[1];
        Assert.Equal((Now.AddMinutes(2), Now.AddDays(-9), true), (chat.Last, chat.Started, chat.OnlyRead is not null));
        var text = ChatFiles.Read(chat, new Progress<double>(), default);
        Assert.True(text.StartsMidway);
        Assert.Equal(["Prompt||When do I plant beans?", "Reply||In May.", "Note|Asked for a secret|Shop password", "Note|Attached file|beans.png", "Note|From another bot|Rain tomorrow", "Note|Routine changed|Water at 7"],
            text.Steps.Select(s => $"{s.Kind}|{s.Name}|{s.Text}"));
        Assert.Equal(Now.AddMinutes(1), text.Steps[0].At);
        Assert.Equal("In May.", ChatFiles.Step(chat, text.Steps[1].Place));
        Assert.False(ChatFiles.Read(list.Chats[0], new Progress<double>(), default).StartsMidway);
        // The app can replace its files afterwards.
        foreach (var file in Directory.GetFiles(Kept)) using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
    }

    [Fact]
    public void A_damaged_file_about_who_is_signed_in_only_hides_the_conversations()
    {
        PutTalk(Bot, Said("user", "Hello", 1));
        var account = store.Watch(Folder);
        File.WriteAllText(Path.Combine(Kept, GrokBot.NameOf("sand.client.slice.client-meta.account-slot")), "{");
        var list = ChatFiles.List(account, default);
        Assert.Equal((0, 1), (list.Chats.Count, list.Unreadable));
    }

    [Fact]
    public void A_conversation_in_a_file_with_a_long_name_is_found_by_its_bot()
    {
        var id = new string('b', 120);
        Put(Prefix + ".roster.last-roster", new { rows = new[] { new { id, name = "Long" } } });
        PutTalk(id, Said("user", "Hello", 1));
        var chat = Assert.Single(ChatFiles.List(store.Watch(Folder), default).Chats);
        Assert.EndsWith(".kblob", chat.File);
        Assert.Equal("Hello", Assert.Single(ChatFiles.Read(chat, new Progress<double>(), default).Steps).Text);
    }
}
