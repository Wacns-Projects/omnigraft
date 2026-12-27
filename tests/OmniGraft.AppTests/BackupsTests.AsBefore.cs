using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Kimi and Grok came later, and most people have neither.
public sealed partial class BackupsTests
{
    [GeneratedRegex(@"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?(Z|(\+|-|\\+u002B)\d\d:\d\d)?")] private static partial Regex Moment();
    [GeneratedRegex(@"[0-9a-f]{8}-([0-9a-f]{4}-){3}[0-9a-f]{12}|[0-9a-f]{32}", RegexOptions.IgnoreCase)] private static partial Regex Id();
    [GeneratedRegex(@"before erasing \d{8}-\d{6}")] private static partial Regex Erasing();

    /// Of the settings only what names an app, as each version adds choices of its own.
    private static JsonNode? OnlyApps(JsonNode? its)
    {
        if (its is JsonArray list) return new JsonArray([.. list.Select(OnlyApps)]);
        if (its is JsonValue value && value.TryGetValue<string>(out var text) && text.StartsWith('{')) return OnlyApps(JsonNode.Parse(text));
        if (its is not JsonObject all) return its?.DeepClone();
        return new JsonObject(all.Where(p => !all.ContainsKey("AppOrder") || p.Key is "AppOrder" or "HiddenApps" or "MutedApps" or "WithNewerApps").Select(p => KeyValuePair.Create(p.Key, OnlyApps(p.Value))));
    }

    /// The sums were taken with the code from before Kimi and Grok, one for all files after each step, with only times, IDs and the place left out. When one differs, a file of these people was changed, and the message has the files of that step.
    [Fact]
    public void Without_Kimi_and_Grok_every_file_is_byte_for_byte_as_before_them()
    {
        var (sums, texts) = (new List<string>(), new List<string>());
        static string Sum(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8];
        void Look(string step)
        {
            var (files, all) = (new List<string>(), new List<string>());
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".lock")).OrderBy(f => f, StringComparer.Ordinal))
            {
                var text = File.ReadAllText(file);
                if (Path.GetFileName(file) is "settings.json" or "undo.json" or "next.json" || file.EndsWith(BackupFile.Ending)) text = OnlyApps(JsonNode.Parse(text))!.ToJsonString();
                text = Id().Replace(Moment().Replace(text.Replace(root.Replace(@"\", @"\\"), "ROOT").Replace(root, "ROOT"), "TIME"), "ID");
                var name = Id().Replace(Erasing().Replace(Path.GetRelativePath(root, file), "before erasing"), "ID");
                files.Add($"{name} {Sum(text)}");
                all.Add($"{files[^1]}\n{text}");
            }
            sums.Add($"{step}: {Sum(string.Join('\n', files))}");
            texts.Add($"{sums[^1]}\n{string.Join('\n', all)}");
        }

        Make("work");
        store.Add(Provider.ChatGpt, "team");
        store.Add(Provider.Antigravity, "side");
        Look("add");
        store.Describe(Provider.Claude, "work", "Berlin", "The big one", false, null, ["Paid"]);
        store.Describe(Provider.ChatGpt, Account.DefaultName, "Home", "Mine", false, null, ["Own"]);
        store.Mark(Provider.Claude, "work", "WB", "Teal");
        new ProjectFolders(store).Tie(store.Saved()[0], Directory.CreateDirectory(Path.Combine(root, "project")).FullName);
        Set(s => { s.Theme = Theme.Dark; s.HiddenApps = [Provider.Antigravity]; });
        Look("note");
        store.Rename(Provider.ChatGpt, "team", "crew");
        store.Remove(Provider.Antigravity, "side", deleteData: false);
        Look("rename and remove");
        Its.SaveDaily();
        var file = Saved();
        store.Describe(Provider.Claude, "work", null, "Another", false, null, []);
        store.Describe(Provider.ChatGpt, Account.DefaultName, null, null, false, null, []);
        Look("backup");
        now = now.AddHours(1);
        Restore(file);
        Look("before the restore");
        Assert.False(Its.Start()!.Failed);
        Look("restore");
        Its.Prepare(NextKind.Undo);
        Assert.False(Its.Start()!.Failed);
        Look("undo");
        File.Delete(In("accounts.json"));
        Make("new");
        Look("lost list");
        Assert.True(Its.Start()!.Failed);
        now = now.AddDays(1);
        Its.SaveDaily();
        Look("next day");
        new Backups(store, () => now) { LookToErase = _ => new(store.Saved(), 0, 0, []), Begin = Work(Bin) }.EraseAccounts(new(store.Saved(), 0, 0, []), _ => { }, default);
        Look("erase accounts");
        new Backups(store, () => now) { EraseRest = (s, _) => Erase.Rest(s, Bin, new(_ => new("T:", 1L << 40, 0, new HashSet<string>()))) }.Start();
        Look("erase");

        var known = Sums.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.True(known.SequenceEqual(sums), "Actual files where they differ:\n" + string.Join('\n', texts.Where((_, i) => !known.Contains(sums[i]))));
    }

    private const string Sums = """
        add: fdbfd38e
        note: 375c8fc9
        rename and remove: c994c813
        backup: 5ef0734d
        before the restore: bb35e93f
        restore: 9c5a2fc6
        undo: 5ef0734d
        lost list: 57ccab34
        next day: 82bbaed9
        erase accounts: 2c6a270d
        erase: db076b99
        """;
}
