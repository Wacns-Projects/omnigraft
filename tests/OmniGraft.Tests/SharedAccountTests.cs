using System.Buffers.Text;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SharedAccountTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private DateTimeOffset now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly List<string> asked = [];
    private readonly HashSet<string> broken = [];
    private bool busy;
    public void Dispose() => Files.DeleteTree(root);

    /// A ChatGPT entry with a made-up sign-in.
    private Account Made(string name, string? id, string? email)
    {
        var store = new AccountStore(root);
        var account = store.Saved().FirstOrDefault(a => a.Name == name) ?? store.Add(Provider.ChatGpt, name);
        var claims = "e30." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(email is null ? "{}" : $$"""{"email":"{{email}}"}""")) + ".sig";
        File.WriteAllText(Path.Combine(account.HomeDir!, "auth.json"),
            $$$"""{"tokens":{"refresh_token":"made-up",{{{(id is null ? "" : $"\"account_id\":\"{id}\",")}}}"id_token":"{{{claims}}}"}}""");
        return account;
    }

    /// As another program would, with nothing kept from the last time but the files.
    private Task<UsageReport> Read(Account account, string? off = null) =>
        Usage.ReadAsync(account, new(root, () => now), new HttpClient(), all: new AccountStore(root).Saved().Select(a => a with { Paused = a.Name == off }).ToList(), codex: (chosen, take, _) =>
        {
            take();
            asked.Add(chosen.Name);
            if (busy) throw new BusyException("Busy.", null);
            return broken.Contains(chosen.Name) ? throw new GraftException("No answer.") : Task.FromResult(new UsageReport([new("Weekly", 40, null)]));
        });

    [Fact]
    public void It_takes_the_account_and_the_email_address_to_be_the_same()
    {
        string? Of(string? id, string? email) => SignIn.Read(Made("work", id, email)).Allowance;
        Assert.NotNull(Of("team", "you@example.com"));
        Assert.Equal(Of("team", "you@example.com"), Of("team", "You@Example.com"));
        Assert.NotEqual(Of("team", "you@example.com"), Of("own", "you@example.com"));
        Assert.NotEqual(Of("team", "you@example.com"), Of("team", "me@example.com"));
        Assert.Null(Of(null, "you@example.com"));
        Assert.Null(Of("team", null));
    }

    [Fact]
    public async Task Two_entries_for_one_account_have_one_minute_together()
    {
        var (work, laptop) = (Made("work", "team", "you@example.com"), Made("laptop", "team", "you@example.com"));
        var own = Made("own", "personal", "you@example.com");
        await Read(work);
        now += TimeSpan.FromSeconds(30);
        Assert.Contains("in 30 seconds", (await Assert.ThrowsAsync<TooSoonException>(() => Read(laptop))).Message);
        // Another workspace of the same person is another account.
        await Read(own);
        Assert.Equal(["work", "own"], asked);

        // A sign-in that can't be read for a moment doesn't give the entry a new minute.
        File.WriteAllText(Path.Combine(work.HomeDir!, "auth.json"), "{");
        await Assert.ThrowsAsync<TooSoonException>(() => Read(work));
        Made("work", "team", "you@example.com");
        now += TimeSpan.FromSeconds(30);
        await Read(laptop);
        // Nor does it matter whose sign-in was used.
        Assert.Equal("work", asked[^1]);
        File.WriteAllText(Path.Combine(laptop.HomeDir!, "auth.json"), "{");
        Assert.Contains("in 60 seconds", (await Assert.ThrowsAsync<TooSoonException>(() => Read(laptop))).Message);
        Assert.All(Directory.GetFiles(Path.Combine(root, "checks")), f => Assert.DoesNotMatch("team|example", Path.GetFileName(f) + File.ReadAllText(f)));
    }

    [Fact]
    public async Task A_wait_holds_for_an_entry_whose_sign_in_was_not_used()
    {
        var (work, laptop) = (Made("work", "team", "you@example.com"), Made("laptop", "team", "you@example.com"));
        await Read(work, off: "laptop");
        now += TimeSpan.FromMinutes(1);
        busy = true;
        // Also when its checks are off and it was asked for by name.
        await Assert.ThrowsAsync<BusyException>(() => Read(laptop, off: "laptop"));
        Assert.Equal(["work", "work"], asked);
        now += TimeSpan.FromMinutes(4);
        File.WriteAllText(Path.Combine(laptop.HomeDir!, "auth.json"), "{");
        Assert.True((await Assert.ThrowsAsync<TooSoonException>(() => Read(laptop))).ServiceAsked);
        // An answer ends it for both.
        (busy, now) = (false, now + TimeSpan.FromMinutes(1));
        await Read(work);
        Made("laptop", "team", "you@example.com");
        now += TimeSpan.FromMinutes(1);
        await Read(laptop);
        Assert.Equal(4, asked.Count);
        // The next refusal is a first one again.
        (busy, now) = (true, now + TimeSpan.FromMinutes(1));
        Assert.Equal(TimeSpan.FromMinutes(5), (await Assert.ThrowsAsync<BusyException>(() => Read(laptop))).Wait);
    }

    [Fact]
    public async Task The_minute_holds_for_an_entry_with_its_checks_off()
    {
        var (work, laptop) = (Made("work", "team", "you@example.com"), Made("laptop", "team", "you@example.com"));
        await Read(work, off: "laptop");
        File.WriteAllText(Path.Combine(laptop.HomeDir!, "auth.json"), "{");
        await Assert.ThrowsAsync<TooSoonException>(() => Read(laptop, off: "laptop"));
        Assert.Equal(["work"], asked);
    }

    [Fact]
    public async Task A_reading_of_another_entry_under_way_leaves_nothing_behind()
    {
        var (work, laptop) = (Made("work", "team", "you@example.com"), Made("laptop", "team", "you@example.com"));
        var file = new ReadGate(root).PathOf(laptop);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<TooSoonException>(() => Read(work));
        Assert.Empty(asked);
        await Read(work);
        Assert.Equal(["work"], asked);
    }

    [Fact]
    public async Task A_sign_in_that_fails_makes_room_for_the_other_one()
    {
        var (work, laptop) = (Made("work", "team", "you@example.com"), Made("laptop", "team", "you@example.com"));
        broken.Add("work");
        await Assert.ThrowsAsync<GraftException>(() => Read(work));
        for (var i = 0; i < 2; i++)
        {
            await Assert.ThrowsAsync<TooSoonException>(() => Read(laptop));
            now += TimeSpan.FromMinutes(1);
            Assert.Single((await Read(work)).Limits);
        }
        Assert.Equal(["work", "laptop", "laptop"], asked);

        // Somebody else signs in there, so it must not be used for this account any more.
        broken.Clear();
        Made("laptop", "other", "me@example.com");
        now += TimeSpan.FromMinutes(1);
        await Read(work);
        Assert.Equal("work", asked[^1]);
    }

    [Fact]
    public async Task The_command_reads_one_account_once_and_answers_for_every_entry()
    {
        Account[] all = [Made("work", "team", "you@example.com"), Made("own", "personal", "you@example.com"), Made("laptop", "team", "you@example.com"), Made("old", null, "you@example.com")];
        var read = await Usage.OnceEachAsync(all, a => { asked.Add(a.Name); return Task.FromResult("read with " + a.Name); });
        Assert.Equal(["work", "own", "old"], asked);
        Assert.Equal([(all[0], "read with work"), (all[1], "read with own"), (all[2], "read with work"), (all[3], "read with old")], read);

        // One that is kept to another network gets its own answer, and nobody else gets that.
        var apart = await Usage.OnceEachAsync(all, a => Task.FromResult(a.Name), a => a.Name != "work");
        Assert.Equal(["work", "own", "laptop", "old"], apart.Select(r => r.Answer));
    }
}
