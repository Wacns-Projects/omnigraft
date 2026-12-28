using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Which terminal OmniGraft opens, and the folders it was opened in last. In terminal.json, as an older version would drop them from the
/// settings with its next change.</summary>
public sealed record TerminalChoice
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public const int MostFolders = 5;

    /// The key of a terminal, or "" for the usual one. A key that isn't known stays, as it can be from a newer version.
    public string Terminal { get; init; } = "";
    /// The newest first.
    public IReadOnlyList<string> Folders { get; init; } = [];

    private static string FileIn(string root) => Path.Combine(root, "terminal.json");

    public static TerminalChoice Load(string root)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<TerminalChoice>(Files.Retry(() => File.ReadAllText(FileIn(root), new UTF8Encoding(false, throwOnInvalidBytes: true))), Json);
            return saved is { Terminal: not null, Folders: not null } && saved.Folders.All(f => f is not null) ? saved : throw new JsonException();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{FileIn(root)} can’t be read. It holds the terminal you chose, so fix it or move it aside."));
        }
    }

    /// Changes what is in the file now. Refuses to replace a file that can't be read.
    public static TerminalChoice Change(string root, Func<TerminalChoice, TerminalChoice> change)
    {
        var changed = change(Load(root));
        Files.WriteAtomic(FileIn(root), JsonSerializer.Serialize(changed, Json));
        return changed;
    }

    public TerminalChoice With(string folder) => this with { Folders = [.. Folders.Where(f => !f.Equals(folder, StringComparison.OrdinalIgnoreCase)).Prepend(folder).Take(MostFolders)] };
}
