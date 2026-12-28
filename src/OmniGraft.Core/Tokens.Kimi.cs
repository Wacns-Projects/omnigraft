using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The token counts in the records of Kimi Code, as its public source writes them (2.11.1): sessions\workspace\session\agents\agent\wire.jsonl.</summary>
internal static class KimiTokens
{
    /// How deep below sessions the records are.
    internal const int Depth = 4;

    /// Named without the workspace, so that a session that is moved stays the same one.
    internal static string? KeyOf(string[] parts) => parts.Length == 5 && parts[2] == "agents" ? string.Join('/', parts[1..]) : null;

    /// The description of the session, which names its folder.
    internal static string AboutOf(FileInfo wire) => Path.Combine(wire.Directory!.Parent!.Parent!.FullName, "state.json");

    /// The project of a session, or null when its description is missing, damaged or older. The title and the last message beside it are passed over.
    /// One that is in use fails, so that whoever asks can try again.
    internal static string? FolderOf(FileInfo wire)
    {
        try
        {
            using var file = new FileStream(AboutOf(wire), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ((JsonElement?)JsonSerializer.Deserialize<JsonElement>(file)).Field("cwd").Text();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException) { return null; }
    }

    /// Kimi only adds to a file, one line for each request. None of them is a running total, whatever its scope is called.
    internal static TokenRecords.Reading Read(string key, Stream stream, long from, string project, CancellationToken cancel)
    {
        var found = new List<TokenRecords.Found>();
        var session = TokenRecords.Session(key);
        stream.Seek(from, SeekOrigin.Begin);
        var read = TokenRecords.EachLine(stream, line =>
        {
            var isUse = line.Span.IndexOf("\"usage.record\""u8) >= 0;
            if (!isUse && (project.Length > 0 || line.Span.IndexOf("\"cwd\""u8) < 0) || TokenRecords.Parse(line) is not { } parsed) return;
            using (parsed)
            {
                JsonElement? entry = parsed.RootElement;
                var type = entry.Field("type").Text();
                // Older versions name the folder only here.
                if (type is "config.update" or "profile.bind" && project.Length == 0)
                    project = TokenRecords.ProjectOf(entry.Field("cwd").Text() ?? entry.Field("environmentDisclosure").Field("cwd").Text() ?? "");
                if (type != "usage.record" || entry.Field("usage") is not { } usage || entry.Field("time").Number() is not (> 0 and <= 253402300799000 and var time)) return;
                // Estimated or partly estimated from the length of the text, when the service named no number.
                if (usage.Field("source") is not null) return;
                var (at, model) = (DateTimeOffset.FromUnixTimeMilliseconds((long)time), entry.Field("model").Text() ?? "");
                // Its writes to the cache are kept for five minutes.
                var use = new TokenUse(at, model, "", session, TokenRecords.Count(usage, "inputOther"), TokenRecords.Count(usage, "inputCacheRead"), TokenRecords.Count(usage, "inputCacheCreation"), 0, TokenRecords.Count(usage, "output"));
                // A fork begins with the lines of the other session, with their old times.
                if (use.Total > 0 && at.Year > 1970) found.Add(new(TokenRecords.Hash($"{(long)time}/{model}/{use.Input}/{use.CacheRead}/{use.CacheWrite}/{use.Output}"), use));
            }
        }, cancel);
        return new(found.Select(f => f with { Use = f.Use with { Project = project } }).ToList(), from + read, project);
    }
}
