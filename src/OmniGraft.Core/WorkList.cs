using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A list of the person's in one file beside accounts.json. It is read and saved as a whole, and never written over one that can't be read.</summary>
public abstract class WorkList<T>(string root, string fileName) where T : class
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, fileName);

    protected abstract bool IsUsable(T? its);
    protected abstract Guid IdOf(T its);

    public IReadOnlyList<T> Load()
    {
        try
        {
            lock (gate)
            {
                if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return [];
                var list = JsonSerializer.Deserialize<List<T>>(text, Json);
                return list is not null && list.All(IsUsable) && list.DistinctBy(IdOf).Count() == list.Count ? list : throw new JsonException();
            }
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read. Fix it or move it aside."));
        }
    }

    public void Save(IReadOnlyList<T> list)
    {
        lock (gate)
        {
            Load();
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(list, Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"{Place} couldn’t be saved.") + " " + e.Message); }
        }
    }
}
