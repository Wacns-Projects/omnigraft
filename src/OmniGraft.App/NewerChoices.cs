using System.Text.Json.Nodes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Keeps choices about Kimi and Grok apart in the file. OmniGraft before 0.7.32 drops a whole list that names an app it doesn't know, and the person's order of the others with it.</summary>
internal static class NewerChoices
{
    private const string Key = "WithNewerApps";
    private static readonly string[] Lists = [nameof(Settings.AppOrder), nameof(Settings.HiddenApps), nameof(Settings.MutedApps)];
    private static readonly string[] Newer = [nameof(Provider.Kimi), nameof(Provider.Grok)];

    private static List<string> Of(JsonNode? list) => list is JsonArray all ? [.. all.OfType<JsonValue>().Select(v => v.ToString())] : [];
    private static JsonArray List(IEnumerable<string> names) => new([.. names.Select(n => (JsonNode)n)]);

    /// As it is saved: each list as an older version knows it, and beside them the whole ones.
    public static JsonObject Apart(JsonObject settings)
    {
        var whole = new JsonObject();
        foreach (var name in Lists)
        {
            var all = Of(settings[name]);
            var known = all.Except(Newer).ToList();
            if (known.Count == all.Count) continue;
            settings[name] = List(known);
            // Where they stand by themselves, nothing was chosen.
            if (name != nameof(Settings.AppOrder) || !all.SequenceEqual(known.Concat(Newer))) whole[name] = List(all);
        }
        if (whole.Count > 0) settings[Key] = whole;
        return settings;
    }

    /// As it is used. Where an older version changed a list since, its choice counts for the apps it knows.
    public static JsonObject Joined(JsonObject saved)
    {
        if (saved[Key] is not { } beside) return saved;
        var its = saved.DeepClone().AsObject();
        its.Remove(Key);
        if (beside is not JsonObject whole) return its;
        foreach (var name in Lists)
        {
            var (all, now) = (Of(whole[name]), Of(its[name]));
            if (all.Count > 0) its[name] = List(all.Except(Newer).SequenceEqual(now) ? all : now.Concat(all.Intersect(Newer)));
        }
        return its;
    }
}
