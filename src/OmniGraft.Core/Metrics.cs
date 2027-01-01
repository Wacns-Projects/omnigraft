using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The figures of this PC for a monitoring system, in the text format of Prometheus, which others read too. With the names of accounts as an assistant would get them, and without an email address, a folder or a conversation.</summary>
public sealed partial class Metrics(string root, Func<DateTimeOffset>? clock = null)
{
    public const string FileName = "metrics.json", Written = "omnigraft.prom";
    private sealed record Choice(string Folder);
    private DateTimeOffset Now => (clock ?? (() => DateTimeOffset.Now))();
    private string Place => Path.Combine(root, FileName);
    /// The file is written every few minutes, also just when the person chooses another folder.
    private readonly Lock gate = new();

    /// The folder that the file goes to, or "" while that is off.
    public string Load()
    {
        try { return Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is { } text ? JsonSerializer.Deserialize<Choice>(text)?.Folder ?? throw new JsonException() : ""; }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read. It says where the file for monitoring systems goes, so fix it or move it aside."));
        }
    }

    /// Writes the first file at once, so that a folder that can't be used is told now.
    public void Save(string folder)
    {
        lock (gate)
        {
            var before = Load();
            if (folder.Length > 0) WriteTo(folder);
            Files.WriteAtomic(Place, JsonSerializer.Serialize(new Choice(folder)));
            // A monitoring system would go on with figures that nobody keeps up to date.
            if (before.Length > 0 && (folder.Length == 0 || !Files.Same(before, folder))) TakeAway(before);
        }
    }

    /// Nothing happens while it is off.
    public void Write()
    {
        lock (gate) if (Load() is { Length: > 0 } folder) WriteTo(folder);
    }

    private void WriteTo(string folder)
    {
        if (StartFolder.Problem(folder) is { } wrong) throw new GraftException(wrong);
        var path = Path.Combine(folder, Written);
        try
        {
            if (File.Exists(path) && !IsOurs(path)) throw new GraftException(Phrase.Of($"{path} is there already and isn’t from OmniGraft. Choose another folder."));
            Files.WriteAtomic(path, Text(PcUsage.Of(root, Now)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The file for monitoring systems couldn’t be written. OmniGraft needs to be allowed to write in that folder.")); }
    }

    private static bool IsOurs(string path) => File.ReadLines(path).FirstOrDefault() == First;

    internal static void TakeAway(string folder)
    {
        var path = Path.Combine(folder, Written);
        try { if (File.Exists(path) && IsOurs(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
