using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>Where a skill in the folder At came from, and Git's codes of its files as they came, by which a change of the person is seen.</summary>
public sealed record SkillOrigin(string At, string Owner, string Repository, string Folder, string Ref, string Commit, IReadOnlyDictionary<string, string> Files)
{
    public string Label => $"{Owner}/{Repository}";
}

/// <summary>Where the skills from the internet came from, in skill-origins.json beside accounts.json. The skills themselves stay as they were made.</summary>
public sealed class SkillOrigins(string root)
{
    public const string FileName = "skill-origins.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly Lock Gate = new();
    private string Place => Path.Combine(root, FileName);

    private sealed record Book
    {
        public IReadOnlyList<SkillOrigin> Skills { get; init; } = [];
        /// What a newer version saves here.
        [JsonExtensionData] public Dictionary<string, JsonElement>? More { get; init; }
    }

    /// By the folder. Throws when the file can't be read.
    public IReadOnlyDictionary<string, SkillOrigin> Load() { lock (Gate) return Read().Skills.GroupBy(s => s.At, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase); }

    public SkillOrigin? Of(string folder) => Load().GetValueOrDefault(Files.Full(folder));

    public void Put(SkillOrigin its) => Change(all => [.. all.Where(s => !Is(s, its.At)), its with { At = Files.Full(its.At) }]);

    /// A copy came from the same place, or from none that is known. Nothing that was copied fails for this.
    internal void Copied(string from, string to) => Try(all => [.. all.Where(s => !Is(s, to)), .. all.Where(s => Is(s, from)).TakeLast(1).Select(s => s with { At = Files.Full(to) })]);
    /// It is gone, or whatever was in this folder.
    internal void Forget(string folder) => Try(all => [.. all.Where(s => !Is(s, folder) && !Files.IsInside(s.At, folder))]);

    /// All that was in one folder is in another now.
    internal void Moved(string from, string to) => Try(all => [.. all.Select(s => Files.IsInside(s.At, from) ? s with { At = Path.Combine(Files.Full(to), Path.GetRelativePath(Files.Full(from), s.At)) } : s)]);

    private static bool Is(SkillOrigin its, string folder) => its.At.Equals(Files.Full(folder), StringComparison.OrdinalIgnoreCase);

    private void Try(Func<IReadOnlyList<SkillOrigin>, IReadOnlyList<SkillOrigin>> change)
    {
        try { if (File.Exists(Place)) Change(change); }
        catch (GraftException) { }
    }

    private void Change(Func<IReadOnlyList<SkillOrigin>, IReadOnlyList<SkillOrigin>> change)
    {
        lock (Gate)
        {
            var book = Read();
            var next = change(book.Skills);
            if (next.SequenceEqual(book.Skills)) return;
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(book with { Skills = next }, Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("OmniGraft couldn’t note where the skill came from.") + " " + e.Message); }
        }
    }

    private Book Read()
    {
        try
        {
            if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return new();
            return JsonSerializer.Deserialize<Book>(text, Json) is { Skills: not null } book && book.Skills.All(s => s is { At.Length: > 0, Owner.Length: > 0, Repository.Length: > 0, Folder: not null, Ref.Length: > 0, Commit.Length: > 0, Files: not null }) ? book : throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read, so nothing was changed. Fix it or move it aside."));
        }
    }
}
