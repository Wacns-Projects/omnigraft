using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The token counts of Grok Build, as its public source writes them (1.0.45): sessions\folder\session\usage.json, which is written anew after each turn.</summary>
internal static class GrokTokens
{
    /// How deep below sessions the records are.
    internal const int Depth = 2;
    // Far more than either file has. Something else would only fill the memory.
    private const long Largest = 256 << 20;
    /// More requests than a turn has. A damaged number must not fill the memory either.
    private const int MostRequests = 10_000;

    /// Named without the folder, so that a session that is moved stays the same one.
    internal static string? KeyOf(string[] parts) => parts.Length == 3 ? string.Join('/', parts[1..]) : null;

    /// The description of the session, which names its folder.
    internal static string AboutOf(FileInfo usage) => Path.Combine(usage.DirectoryName!, "summary.json");

    /// The project of a session, or null for a helper, whose tokens are in the turns of the session that started it.
    /// Without this description nobody can tell, so the session is then left as it was counted before, and tried again.
    internal static string? FolderOf(FileInfo usage)
    {
        using var stream = new FileStream(AboutOf(usage), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var parsed = Whole(stream);
        JsonElement? about = parsed.RootElement;
        if (about.Field("info") is not { } info) throw new IOException(Phrase.Of("It is damaged."));
        // A copy that Grok made to work in belongs to the project it was made from.
        return about.Field("session_kind").Text()?.StartsWith("subagent", StringComparison.Ordinal) == true ? null
            : about.Field("source_workspace_dir").Text() ?? info.Field("cwd").Text() ?? "";
    }

    /// Only the turns. The sum of the session beside them has the same tokens again.
    internal static TokenRecords.Reading Read(string key, Stream stream, string project, CancellationToken cancel)
    {
        var found = new List<TokenRecords.Found>();
        var session = TokenRecords.Session(key);
        using var parsed = Whole(stream);
        foreach (var each in parsed.RootElement.Field("turns").Items())
        {
            cancel.ThrowIfCancellationRequested();
            JsonElement? turn = each;
            if (turn.Field("endedAt").Date() is not { } at) continue;
            var models = turn.Field("modelUsage") is { ValueKind: JsonValueKind.Object } all ? all.EnumerateObject().Select(m => (Name: NameOf(m), Counts: m.Value)).ToList() : [];
            if (models.Count == 0) models.Add((turn.Field("primaryModelId").Text() ?? "", each));
            foreach (var (model, counts) in models)
            {
                // Grok counts the cache as part of the input, and thinking as part of the output.
                var (input, cached, written, output) = (TokenRecords.Count(counts, "inputTokens"), TokenRecords.Count(counts, "cachedReadTokens"), TokenRecords.Count(counts, "cacheCreationTokens"), TokenRecords.Count(counts, "outputTokens"));
                var fresh = Math.Max(0, input - cached - written);
                // Such as when helpers were still at work as the turn ended.
                var isLow = new[] { turn, counts }.Any(c => c.Field("usageIsIncomplete") is { ValueKind: JsonValueKind.True });
                // A price can depend on the size of a request, and Grok saves only what those of a turn used together. So each gets an equal share.
                var requests = (int)Math.Clamp(Math.Min(TokenRecords.Count(counts, "modelCalls"), fresh + cached + written + output), 1, MostRequests);
                for (var i = 0; i < requests; i++)
                {
                    // Whole numbers that add up to exactly what was saved.
                    long Share(long of) => of * (i + 1) / requests - of * i / requests;
                    var use = new TokenUse(at, model, project, session, Share(fresh), Share(cached), Share(written), 0, Share(output), IsLow: isLow);
                    // A fork begins with the turns of the other session, with their old times.
                    if (use.Total > 0) found.Add(new(TokenRecords.Hash($"{turn.Field("endedAt").Text()}/{TokenRecords.Count(turn, "turnNumber")}/{model}/{i}"), use));
                }
            }
        }
        return new(found, 0, project);
    }

    private static string NameOf(JsonProperty model)
    {
        try { return model.Name; }
        catch (InvalidOperationException) { return ""; } // half of a surrogate pair
    }

    /// Half a file is no reason to forget what was counted, so it counts as one that can't be read.
    private static JsonDocument Whole(Stream stream)
    {
        if (stream.Length > Largest) throw new IOException(Phrase.Of("It is too large."));
        try { return JsonDocument.Parse(stream); }
        catch (JsonException e) { throw new IOException(Phrase.Of("It is damaged."), e); }
    }
}
