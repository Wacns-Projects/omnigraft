using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What an assistant can look up in past conversations, and what never gets to it.
public sealed class McpMemoryTests : IDisposable
{
    private const string On = """{"MemoryForPrograms":true,"AcceptedRisks":["Memory"]}""";
    private static readonly string Key = "gh" + "p_" + string.Concat(Enumerable.Range(0, 36).Select(i => "aB3dE5gH7j"[i % 10]));
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly AccountStore store;
    private readonly Account work;
    private readonly McpMemory memory;

    public McpMemoryTests()
    {
        store = new(root);
        work = store.Add(Provider.Claude, "work");
        memory = new(root, store.Saved, () => new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        Set(On);
    }
    public void Dispose() => Files.DeleteTree(root);

    private void Set(string json) => File.WriteAllText(Path.Combine(root, "settings.json"), json);
    private static string Id(int n) => $"0000000{n}-1111-4111-8111-111111111111";
    private void Said(int n, string day, string folder, string prompt, string reply = "Done")
    {
        var file = Path.Combine(work.HomeDir!, "projects", "C--made-up", Id(n) + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllLines(file, new object[]
        {
            new { type = "user", uuid = $"a{n}", sessionId = Id(n), cwd = folder, timestamp = day + "T10:00:00Z", message = new { role = "user", content = prompt } },
            new { type = "assistant", uuid = $"b{n}", parentUuid = $"a{n}", sessionId = Id(n), cwd = folder, timestamp = day + "T10:01:00Z", message = new { role = "assistant", id = $"m{n}", model = "claude-opus-5-5", content = new object[] { new { type = "text", text = reply }, new { type = "tool_use", id = $"t{n}", name = "Bash", input = new { command = "echo printed-word" } } } } },
            new { type = "user", uuid = $"c{n}", parentUuid = $"b{n}", sessionId = Id(n), cwd = folder, timestamp = day + "T10:02:00Z", message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = $"t{n}", content = "printed-word" } } } },
        }.Select(l => JsonSerializer.Serialize(l)));
        File.SetLastWriteTimeUtc(file, DateTime.Parse(day + "T10:02:00Z").ToUniversalTime());
    }
    private async Task<JsonElement> Do(string tool, object? arguments = null) =>
        JsonSerializer.Deserialize<JsonElement>(await memory.Tools.Single(t => t.Name == tool).Run(JsonSerializer.SerializeToElement(arguments ?? new { }), default));
    private async Task<string> Refused(string tool, object arguments) => (await Assert.ThrowsAsync<McpProblem>(() => Do(tool, arguments))).Message;
    private async Task<List<JsonElement>> Find(string words) => [.. (await Do("search_past_work", new { words })).GetProperty("found").EnumerateArray()];

    [Theory]
    [InlineData(On, true)]
    [InlineData("""{"MemoryForPrograms":true}""", false)]
    [InlineData("""{"MemoryForPrograms":true,"ControlByPrograms":true,"AcceptedRisks":["Control"]}""", false)]
    [InlineData("damaged", false)]
    public async Task It_needs_its_own_switch_and_its_own_warning(string json, bool on)
    {
        Set(json);
        Assert.Equal(on, McpMemory.IsOn(root));
        if (on) return;
        Assert.Contains("turned this off", await Refused("search_past_work", new { words = "invoice" }));
        Assert.Contains("turned this off", await Refused("past_topics", new { }));
    }

    [Fact]
    public async Task What_was_said_is_found_newest_first_and_can_be_read()
    {
        Said(1, "2026-12-01", @"C:\shop", "Make the invoice blue", "The invoice is blue now");
        Said(2, "2026-12-20", @"C:\shop", "Print the invoice");
        var found = await Find("invoice");
        Assert.Equal(["2", "1"], found.Select(f => f.GetProperty("messages").GetInt32() == 2 ? "1" : "2"));
        Assert.All(found, f => Assert.Equal(("shop", "work"), (f.GetProperty("project").GetString(), f.GetProperty("account").GetString())));
        var read = await Do("read_past_work", new { number = found[1].GetProperty("number").GetString() });
        var text = read.GetProperty("text").GetString()!;
        Assert.True(text.IndexOf("Make the invoice blue", StringComparison.Ordinal) < text.IndexOf("The invoice is blue now", StringComparison.Ordinal));
        Assert.DoesNotContain("printed-word", text);
        Assert.Empty(await Find("printed-word"));
        Assert.Contains("only 1", await Refused("read_past_work", new { number = "1", part = "2" }));
        Assert.Contains("no such number", await Refused("read_past_work", new { number = "9" }));
    }

    [Fact]
    public async Task A_key_is_neither_shown_nor_can_it_be_guessed_by_searching()
    {
        Said(1, "2026-12-01", @"C:\shop", $"The deploy uses {Key} for now");
        var found = Assert.Single(await Find("deploy"));
        Assert.DoesNotContain(Key[4..12], found.GetRawText());
        Assert.DoesNotContain(Key[4..12], (await Do("read_past_work", new { number = "1" })).GetRawText());
        Assert.Empty(await Find(Key[..12]));
        Assert.DoesNotContain(@"C:\\", found.GetRawText());
    }

    [Fact]
    public async Task Names_of_persons_and_keys_that_were_cut_off_stay_here()
    {
        Said(1, "2026-12-01", "/home/sam", $"The new deploy of the web shop uses the key {Key} for now and goes on for quite a while after it");
        Said(2, "2026-12-02", @"D:\Users\sam", "Deploy it");
        Said(3, "2026-12-03", @"\\wsl.localhost\Ubuntu\home\sam", "Deploy it again");
        Said(4, "2026-12-04", "/home/sam/shop", "Deploy the shop");
        var found = await Find("deploy");
        Assert.Equal(["shop", "home folder", "home folder", "home folder"], found.Select(f => f.GetProperty("project").GetString()));
        Assert.All(found, f => Assert.DoesNotContain(Key[4..8], f.GetRawText()));
        Assert.DoesNotContain(Key[4..8], (await Do("past_topics")).GetRawText());
    }

    [Fact]
    public async Task What_the_person_hid_stays_hidden_also_when_it_was_found_before()
    {
        Said(1, "2026-12-01", @"C:\shop", "Make the invoice blue");
        Assert.Single(await Find("invoice"));
        new ChatNotes(root).Change([ChatNotes.KeyOf(Assert.Single(ChatFiles.List(work, default).Chats))], n => n with { Hidden = true });
        Assert.Empty(await Find("invoice"));
        Assert.Contains("isn't there", await Refused("read_past_work", new { number = "1" }));
        Assert.Empty((await Do("past_topics")).GetProperty("projects").EnumerateArray());
    }

    [Fact]
    public async Task Topics_are_what_comes_up_again_in_a_project()
    {
        foreach (var (n, text) in new[] { (1, "Please fix the invoice layout"), (2, "The invoice needs a logo"), (3, "Add a discount to the invoice") }) Said(n, "2026-12-0" + n, @"C:\shop", text);
        Said(4, "2026-12-09", @"C:\garden", "Water sensors report nothing");
        var projects = (await Do("past_topics")).GetProperty("projects").EnumerateArray().ToList();
        Assert.Equal(["shop", "garden"], projects.Select(p => p.GetProperty("project").GetString()));
        Assert.Equal(["invoice"], projects[0].GetProperty("topics").EnumerateArray().Select(t => t.GetString()));
        Assert.Contains("sensors", projects[1].GetProperty("topics").EnumerateArray().Select(t => t.GetString()));
    }

    [Fact]
    public async Task A_word_of_every_project_is_no_topic_and_one_word_stands_there_once()
    {
        var n = 0;
        foreach (var (folder, word) in new[] { ("shop", "invoice"), ("garden", "sensor"), ("site", "banner") })
            foreach (var end in new[] { "", "s" }) Said(++n, "2026-12-0" + n, @"C:\" + folder, $"Colour the {word}{end} with the {word}");
        foreach (var project in (await Do("past_topics")).GetProperty("projects").EnumerateArray())
            Assert.Single(project.GetProperty("topics").EnumerateArray());
    }
}
