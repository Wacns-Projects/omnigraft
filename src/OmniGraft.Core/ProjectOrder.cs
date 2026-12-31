using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>Accounts of ChatGPT that share conversations get the same projects in the same order. The one whose app wrote last decides. The pinned conversations of the Claude app
/// are in the entries of its list, which go along with the conversations.</summary>
internal static class ProjectOrder
{
    internal const string FileName = ".codex-global-state.json";
    private const string Projects = "local-projects", Order = "project-order";

    /// Nothing of it is worth an error: a file that is open, damaged or in another form stays as it is.
    public static int Share(IReadOnlyList<Account> accounts, Func<Account, bool> isOpen)
    {
        var all = accounts.Select(a => (Account: a, File: new FileInfo(Path.Combine(TokenRecords.Home(a), FileName)))).Where(a => a.File.Exists && !a.File.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(a => (a.Account, a.File, State: Read(a.File.FullName))).Where(a => a.State is not null).OrderByDescending(a => a.File.LastWriteTimeUtc).ToList();
        if (all.Count < 2 || all[0].State![Projects] is not JsonObject from || all[0].State![Order] is not JsonArray order) return 0;
        var count = 0;
        foreach (var (account, file, state) in all.Skip(1))
        {
            if (state![Projects] is not (null or JsonObject) || state[Order] is not (null or JsonArray) || isOpen(account)) continue;
            var there = state[Projects] as JsonObject ?? [];
            var next = (JsonObject)there.DeepClone();
            var ids = new List<string>();
            foreach (var id in order.Select(Text).OfType<string>())
            {
                if (from[id] is not JsonObject its || Roots(its) is not { Count: > 0 } roots) continue;
                // The same folder can be a project of another ID there.
                var same = next.ContainsKey(id) ? id : next.FirstOrDefault(p => p.Value is JsonObject other && Roots(other).SetEquals(roots)).Key;
                if (same is null)
                {
                    var made = new JsonObject();
                    // Not what ties it to a project of the account online.
                    foreach (var name in new[] { "id", "name", "rootPaths", "createdAt", "updatedAt" }) if (its[name] is { } value) made[name] = value.DeepClone();
                    next[same = id] = made;
                }
                ids.Add(same);
            }
            // Those that only this one has come after them, in their own order.
            ids.AddRange((state[Order] as JsonArray ?? []).Select(Text).OfType<string>().Where(i => !ids.Contains(i)).ToList());
            var sorted = new JsonArray([.. ids.Select(i => (JsonNode?)i)]);
            if (JsonNode.DeepEquals(next, there) && JsonNode.DeepEquals(sorted, state[Order])) continue;
            (state[Projects], state[Order]) = (next, sorted);
            try { Files.WriteAtomic(file.FullName, state.ToJsonString()); File.SetLastWriteTimeUtc(file.FullName, file.LastWriteTimeUtc); count++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return count;

        static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
        static HashSet<string> Roots(JsonObject project) => (project["rootPaths"] as JsonArray ?? []).Select(Text).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        static JsonObject? Read(string file)
        {
            try { return JsonNode.Parse(File.ReadAllBytes(file)) as JsonObject; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
        }
    }
}
