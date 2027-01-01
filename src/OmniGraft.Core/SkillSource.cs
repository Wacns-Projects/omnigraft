using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A public repository on GitHub that was found by words.</summary>
public sealed record SkillPlace(string Name, string About, long Stars);

/// <summary>A repository as it was at one commit. Ref is what was asked for: a branch, or HEAD for its usual one.</summary>
public sealed record SkillRepository(string Owner, string Name, string Ref, string Commit)
{
    public string Label => $"{Owner}/{Name}";
}

/// <summary>A file of a skill. Sha is Git's own code of its content, so whatever comes under this name can be checked with it.</summary>
public sealed record SkillFile(string Name, string Sha, long Size, bool MayRun);

/// <summary>A skill in a repository. WhyNot says why it can't be added, or is null.</summary>
public sealed record FoundSkill(SkillRepository From, string Folder, string Name, IReadOnlyList<SkillFile> Files, string? WhyNot)
{
    public long Size => Files.Sum(f => f.Size);
}

public sealed record SkillList(SkillRepository From, IReadOnlyList<FoundSkill> Skills);

/// <summary>A file with what is in it.</summary>
public sealed record SkillContent(SkillFile File, byte[] Bytes)
{
    /// Also by how it begins, whatever its name is.
    public bool MayRun => File.MayRun || Bytes is [(byte)'#', (byte)'!', ..] or [(byte)'M', (byte)'Z', ..];
    /// Null when it isn't a text.
    public string? Text => TextOf(Bytes);
    internal static string? TextOf(byte[] bytes) => bytes.AsSpan().Contains((byte)0) ? null : Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').ReplaceLineEndings("\n");
}

/// <summary>Finds skills in public repositories on GitHub and gets their files, only when the person says so and without a sign-in. GitHub gets the words or the name of the repository, and nothing else.
/// By docs.github.com/en/rest: search, commits, git/trees and the limits, seen on 1 January 2027. Nothing is written here.</summary>
public static class SkillSource
{
    public const int MostFiles = 300, LongestPath = 160;
    public const long Largest = 20 << 20;
    private const int LongestAnswer = 16 << 20, MostSkills = 1_000;
    private static readonly HttpClient Web = new(Internet.Handler(InternetUse.Skills, redirects: true, connect: TimeSpan.FromSeconds(10))) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    internal sealed record Asked(string Owner, string Name, IReadOnlyList<string> Rest);

    /// Whether it names a repository, and isn't words to look for.
    public static bool IsAddress(string typed) => typed.Trim() is var its && (its.Contains("://", StringComparison.Ordinal) || its.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase) || !its.Contains(' ') && its.Contains('/'));

    /// Owner and name, or an address as the browser shows it, also of a folder or of the SKILL.md in it.
    internal static Asked Read(string typed)
    {
        var path = typed.Trim();
        if (path.Contains("://", StringComparison.Ordinal) || path.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(path.Contains("://", StringComparison.Ordinal) ? path : "https://" + path, UriKind.Absolute, out var its) || its.Scheme is not ("https" or "http") || its.Host.ToLowerInvariant() is not ("github.com" or "www.github.com"))
                throw new GraftException(Phrase.Of("Only addresses that begin with https://github.com/ work here."));
            path = Uri.UnescapeDataString(its.AbsolutePath);
        }
        var parts = path.Trim('/').Split('/');
        if (parts.Length < 2 || !Regex.IsMatch(parts[0], @"^[A-Za-z0-9][A-Za-z0-9-]{0,38}\z") || parts.Length > 2 && (parts.Length < 4 || parts[2] is not ("tree" or "blob"))) throw Unclear();
        var name = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        if (!Regex.IsMatch(name, @"^[A-Za-z0-9._-]{1,100}\z") || name is "." or "..") throw Unclear();
        var rest = parts.Skip(3).ToList();
        if (parts.Length > 2 && parts[2] == "blob") rest.RemoveAt(rest.Count - 1);
        if (rest.Any(p => p is "" or "." or ".." || p.Contains('\\'))) throw Unclear();
        return new(parts[0], name, rest);
        static GraftException Unclear() => new(Phrase.Of("Give the address of a repository on GitHub, or its owner and name with a / between them."));
    }

    /// The first ones that GitHub finds. Those that their owner has closed are left out.
    public static async Task<IReadOnlyList<SkillPlace>> FindAsync(string words, CancellationToken cancel = default, HttpClient? web = null)
    {
        words = string.Join(' ', words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (words.Length is 0 or > 100) throw new GraftException(Phrase.Of("Type a few words to look for."));
        var (code, body) = await GetAsync($"https://api.github.com/search/repositories?per_page=30&q={Uri.EscapeDataString(words + " skill")}", "application/vnd.github+json", LongestAnswer, cancel, web);
        if (code != HttpStatusCode.OK) throw Odd(code);
        return Parsed(body, all => (IReadOnlyList<SkillPlace>)[.. (all.Field("items") is { ValueKind: JsonValueKind.Array } items ? items.EnumerateArray() : default(JsonElement.ArrayEnumerator)).Where(i => i.Field("archived") is not { ValueKind: JsonValueKind.True })
            .Select(i => new SkillPlace(i.Field("full_name").Text() ?? "", ToolShelf.Short(i.Field("description").Text()), i.Field("stargazers_count") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var stars) ? stars : 0)).Where(p => p.Name.Contains('/'))]);
    }

    /// All skills of a repository, or those in the folder that its address names.
    public static async Task<SkillList> ListAsync(string typed, CancellationToken cancel = default, HttpClient? web = null)
    {
        var asked = Read(typed);
        if (asked.Rest.Count == 0) return await ListAsync(asked.Owner, asked.Name, "HEAD", "", cancel, web);
        // A branch can have a / in its name, and only GitHub knows where it ends.
        for (var i = 1; i <= Math.Min(3, asked.Rest.Count); i++)
            if (await CommitAsync(asked.Owner, asked.Name, string.Join('/', asked.Rest.Take(i)), cancel, web) is { } commit)
                return await ListAsync(new(asked.Owner, asked.Name, string.Join('/', asked.Rest.Take(i)), commit), string.Join('/', asked.Rest.Skip(i)), cancel, web);
        throw NotThere();
    }

    internal static async Task<SkillList> ListAsync(string owner, string name, string from, string folder, CancellationToken cancel, HttpClient? web) =>
        await ListAsync(new(owner, name, from, await CommitAsync(owner, name, from, cancel, web) ?? throw NotThere()), folder, cancel, web);

    private static GraftException NotThere() => new(Phrase.Of("There is no public repository or branch at this address."));

    /// The state that a branch has now, or null when there is none of this name.
    internal static async Task<string?> CommitAsync(string owner, string name, string from, CancellationToken cancel, HttpClient? web)
    {
        var (code, body) = await GetAsync($"https://api.github.com/repos/{owner}/{name}/commits/{Escaped(from)}", "application/vnd.github.sha", 1 << 16, cancel, web);
        if (code is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity or HttpStatusCode.Conflict) return null;
        if (code != HttpStatusCode.OK) throw Odd(code);
        return Encoding.UTF8.GetString(body).Trim() is var its && IsCode(its) ? its : throw Unreadable();
    }

    internal static async Task<SkillList> ListAsync(SkillRepository from, string folder, CancellationToken cancel, HttpClient? web)
    {
        var (code, body) = await GetAsync($"https://api.github.com/repos/{from.Owner}/{from.Name}/git/trees/{from.Commit}?recursive=1", "application/vnd.github+json", LongestAnswer, cancel, web);
        if (code != HttpStatusCode.OK) throw code is HttpStatusCode.NotFound ? NotThere() : Odd(code);
        return new(from, Parsed(body, all =>
        {
            // Something could be missing without a word.
            if (all.Field("truncated") is { ValueKind: JsonValueKind.True }) throw new GraftException(Phrase.Of("This repository is too large to be listed as a whole. Download the skill yourself, and add it from its folder."));
            if (all.Field("tree") is not { ValueKind: JsonValueKind.Array } tree) throw Unreadable();
            var entries = tree.EnumerateArray().Where(e => e.Field("type").Text() != "tree").Select(e => (Path: e.Field("path").Text() ?? "", Mode: e.Field("mode").Text() ?? "", Sha: e.Field("sha").Text() ?? "", Size: e.Field("size") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var size) ? size : 0)).ToList();
            var inside = folder.Length == 0 ? "" : folder + "/";
            return (IReadOnlyList<FoundSkill>)[.. entries.Where(e => (e.Path == "SKILL.md" || e.Path.EndsWith("/SKILL.md", StringComparison.Ordinal)) && e.Path.StartsWith(inside, StringComparison.Ordinal)).Take(MostSkills).Select(e =>
            {
                var its = e.Path == "SKILL.md" ? "" : e.Path[..^"/SKILL.md".Length];
                var start = its.Length == 0 ? "" : its + "/";
                var files = entries.Where(f => f.Path.StartsWith(start, StringComparison.Ordinal)).Select(f => (Name: f.Path[start.Length..], f.Mode, f.Sha, f.Size)).ToList();
                var name = its.Length == 0 ? from.Name : its.Split('/')[^1];
                return new FoundSkill(from, its, name, [.. files.Select(f => new SkillFile(f.Name, f.Sha, f.Size, f.Mode == "100755" || MayRun(f.Name))).OrderBy(f => f.Name != "SKILL.md").ThenBy(f => f.Name, StringComparer.Ordinal)], WhyNot(name, files));
            }).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Folder, StringComparer.Ordinal)];
        }));
    }

    private static string? WhyNot(string name, IReadOnlyList<(string Name, string Mode, string Sha, long Size)> files) =>
        files.Any(f => f.Mode is not ("100644" or "100755")) ? Phrase.Of("It has a link to something else in it, which OmniGraft doesn’t follow.")
        : !IsSafe(name) || files.Any(f => !IsSafe(f.Name) || !IsCode(f.Sha)) || files.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() < files.Count ? Phrase.Of("It has files whose names don’t work on Windows.")
        : files.Count > MostFiles ? Phrase.Count(MostFiles, $"It has more than 1 file, which is too much for a skill.", $"It has more than {MessageNumbers.Count(MostFiles):count} files, which is too much for a skill.")
        : files.Sum(f => f.Size) > Largest ? Phrase.Of($"It is larger than {BinWatch.Size(Largest)}, which is too much for a skill.") : null;

    /// Only down from its own folder, and nothing that Windows takes for a device, another stream or another name.
    internal static bool IsSafe(string path) => path.Length is > 0 and <= LongestPath && path.Split('/').All(p => p.Length > 0 && p[^1] is not ('.' or ' ') && p[0] != ' ' && !p.Equals(".git", StringComparison.OrdinalIgnoreCase)
        && !p.Any(c => char.IsControl(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' or '\\' || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse)
        && !Regex.IsMatch(p.Split('.')[0].TrimEnd(), @"^(con|prn|aux|nul|conin\$|conout\$|(com|lpt)[0-9\u00B9\u00B2\u00B3])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

    /// By its name, as an agent can start each of these.
    internal static bool MayRun(string name) => Path.GetExtension(name).ToLowerInvariant() is ".py" or ".pyw" or ".sh" or ".bash" or ".zsh" or ".fish" or ".ps1" or ".psm1" or ".psd1" or ".bat" or ".cmd" or ".exe" or ".dll" or ".com" or ".scr" or ".msi"
        or ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" or ".jsx" or ".tsx" or ".rb" or ".pl" or ".php" or ".lua" or ".go" or ".rs" or ".cs" or ".java" or ".jar" or ".vbs" or ".vbe" or ".wsf" or ".hta" or ".reg" or ".lnk" or ".url" or ".node" or ".so" or ".dylib" or ".whl" or ".applescript" or ".ahk";

    /// All its files, or only these.
    public static async Task<IReadOnlyList<SkillContent>> DownloadAsync(FoundSkill its, IReadOnlyList<SkillFile>? only = null, CancellationToken cancel = default, HttpClient? web = null)
    {
        if (its.WhyNot is { } why) throw new GraftException(why);
        var (files, start) = (only ?? its.Files, its.Folder.Length == 0 ? "" : its.Folder + "/");
        var all = new ConcurrentDictionary<string, SkillContent>();
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancel }, async (file, end) =>
        {
            var (code, body) = await GetAsync($"https://raw.githubusercontent.com/{its.From.Owner}/{its.From.Name}/{its.From.Commit}/{Escaped(start + file.Name)}", "*/*", file.Size, end, web);
            if (code != HttpStatusCode.OK) throw Odd(code);
            // Whoever answered: it is what this commit has, or nothing.
            if (body.Length != file.Size || CodeOf(body) != file.Sha) throw new GraftException(Phrase.Of($"“{file.Name}” came differently from how GitHub lists it, so nothing was added. Try again."));
            all[file.Name] = new(file, body);
        });
        return [.. files.Select(f => all[f.Name])];
    }

    /// As Git counts a file: https://git-scm.com/book/en/v2/Git-Internals-Git-Objects
    internal static string CodeOf(byte[] bytes) => Convert.ToHexStringLower(SHA1.HashData([.. Encoding.ASCII.GetBytes("blob " + bytes.Length + "\0"), .. bytes]));
    internal static bool IsCode(string text) => text.Length == 40 && text.All(char.IsAsciiHexDigitLower);
    internal static string Escaped(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private static T Parsed<T>(byte[] body, Func<JsonElement, T> read)
    {
        try { using var all = JsonDocument.Parse(body); return read(all.RootElement); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw Unreadable(); }
    }
    private static GraftException Unreadable() => new(Phrase.Of("GitHub answered in a way that OmniGraft doesn’t know."));
    private static GraftException Odd(HttpStatusCode code) => new(Phrase.Of($"GitHub couldn’t answer ({(int)code}). Try again later."));

    private static async Task<(HttpStatusCode Code, byte[] Body)> GetAsync(string address, string accept, long most, CancellationToken cancel, HttpClient? web)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.TryAddWithoutValidation("User-Agent", "OmniGraft");
            request.Headers.TryAddWithoutValidation("Accept", accept);
            using var answer = await (web ?? Web).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) throw TooOften(answer);
            await using var stream = await answer.Content.ReadAsStreamAsync(limit.Token);
            using var body = new MemoryStream();
            var part = new byte[1 << 16];
            for (int read; (read = await stream.ReadAsync(part, limit.Token)) > 0;)
            {
                // What a refusal says is read by nobody.
                if (body.Length + read > most) return answer.IsSuccessStatusCode ? throw new GraftException(Phrase.Of("GitHub sent more than it had announced, so nothing was added.")) : (answer.StatusCode, []);
                body.Write(part, 0, read);
            }
            return (answer.StatusCode, body.ToArray());
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new GraftException(Phrase.Of("GitHub didn’t answer in time.")); }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new GraftException(Phrase.Of("GitHub can’t be reached now. Check the internet connection.")); }
    }

    /// Without a sign-in GitHub answers 60 questions in an hour, and says when it goes on.
    private static GraftException TooOften(HttpResponseMessage answer)
    {
        var wait = answer.Headers.TryGetValues("x-ratelimit-reset", out var at) && long.TryParse(at.FirstOrDefault(), out var seconds) ? (int)Math.Clamp(Math.Ceiling((seconds - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) / 60.0), 1, 60) : 60;
        return new(Phrase.Count(wait, $"GitHub answers only so many questions in an hour. Try again in 1 minute.", $"GitHub answers only so many questions in an hour. Try again in {MessageNumbers.Count(wait):count} minutes."));
    }
}
