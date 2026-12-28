using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>How the person sorted a conversation. The app that has it knows nothing of this. Name is "" for its own title.</summary>
public sealed record ChatNote
{
    public string Name { get; init; } = "";
    /// Without the #, sorted, and each once whatever its case.
    public IReadOnlyList<string> Tags { get; init; } = [];
    public bool Pinned { get; init; }
    public bool Hidden { get; init; }

    [JsonIgnore] public bool IsEmpty => this is { Name: "", Tags.Count: 0, Pinned: false, Hidden: false };

    public const int LongestName = 200, LongestTag = 40, MostTags = 20;

    /// Tags as they are typed, with commas between them.
    public static IReadOnlyList<string> TagsIn(string text) => text.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(t => Tidy(t.TrimStart('#'), LongestTag)).Where(t => t.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(MostTags).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    /// On one line. A sign of several parts, such as an emoji or a letter with its accent, is kept whole or left out.
    public static string Tidy(string text, int longest)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= longest) return line;
        var end = 0;
        for (int next; (next = end + StringInfo.GetNextTextElementLength(line, end)) <= longest;) end = next;
        // One sign can have any number of parts.
        if (end == 0) end = char.IsHighSurrogate(line[longest - 1]) ? longest - 1 : longest;
        return line[..end].TrimEnd();
    }
}

/// <summary>The notes about conversations, in conversations.json beside accounts.json. Nothing in the apps' own records is changed.</summary>
public sealed class ChatNotes(string root)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, "conversations.json");

    /// The same for each copy of a conversation, whatever account's folder it is in.
    public static string KeyOf(Chat chat) => $"{Providers.Key(chat.Home.Provider)}/{chat.Id.ToLowerInvariant()}";

    /// Nobody can make these again but the person, so a file that can't be read is an error and not an empty list.
    public IReadOnlyDictionary<string, ChatNote> Load() { lock (gate) return Read(); }

    /// Hands back all of them after the change.
    public IReadOnlyDictionary<string, ChatNote> Change(IEnumerable<string> keys, Func<ChatNote, ChatNote> change)
    {
        lock (gate)
        {
            // Never written over one that can't be read.
            var notes = Read();
            foreach (var key in keys)
                if (change(notes.GetValueOrDefault(key) ?? new()) is { IsEmpty: false } next) notes[key] = next;
                else notes.Remove(key);
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(new SortedDictionary<string, ChatNote>(notes, StringComparer.Ordinal), Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The names and tags of conversations couldn't be saved. {e.Message}")); }
            return notes;
        }
    }

    private Dictionary<string, ChatNote> Read()
    {
        try
        {
            var text = Files.Retry(() => File.ReadAllText(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)));
            var notes = JsonSerializer.Deserialize<Dictionary<string, ChatNote>>(text, Json);
            return notes is not null && notes.Values.All(n => n is { Name: not null, Tags: not null } && n.Tags.All(t => t is not null)) ? notes : throw new JsonException();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can't be read, so nothing was changed. Fix it or move it aside."));
        }
    }
}
