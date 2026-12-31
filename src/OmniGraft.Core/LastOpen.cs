using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Which accounts have their app open, in open-accounts.json, to open them again after Windows restarts. There only while the person wants that.</summary>
public sealed class LastOpen(string root)
{
    public const string FileName = "open-accounts.json";
    private string Place => Path.Combine(root, FileName);

    /// One that can't be read only means that nothing is opened.
    public IReadOnlyList<AccountLink> Load()
    {
        try { return Files.ReadIfThere(Place) is { } text && JsonSerializer.Deserialize<List<AccountLink?>>(text) is { } all ? [.. all.OfType<AccountLink>().Where(a => a.Key is not null)] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return []; }
    }

    public void Save(IReadOnlyList<AccountLink> open)
    {
        if (open.Count > 0) Files.WriteAtomic(Place, JsonSerializer.Serialize(open));
        else if (File.Exists(Place)) File.Delete(Place);
    }
}
