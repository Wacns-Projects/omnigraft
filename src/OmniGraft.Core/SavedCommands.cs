using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>A line that the person types often in a terminal.</summary>
public sealed record SavedCommand(Guid Id, string Name, string Text)
{
    public const int LongestName = 60, LongestText = 4000;
}

/// <summary>Where WebView2 keeps what it needs for the terminals: nothing of what stands in them.</summary>
public static class TerminalPage
{
    public const string FolderName = "terminal-page";
}

/// <summary>The list of saved commands. A list that can't be read is never written over.</summary>
public sealed class SavedCommands(string root)
{
    public const string FileName = "saved-commands.json";
    public const int Most = 100;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, FileName);

    public IReadOnlyList<SavedCommand> Load()
    {
        try
        {
            lock (gate)
            {
                if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return [];
                var list = JsonSerializer.Deserialize<List<SavedCommand>>(text, Json);
                return list is not null && list.All(IsUsable) && list.DistinctBy(c => c.Id).Count() == list.Count ? list : throw new JsonException();
            }
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read, so there are no saved commands. Fix it or move it aside."));
        }
    }

    /// Somebody could have put a line break in the file, which would send the command by itself.
    private static bool IsUsable(SavedCommand? c) => c is { Name.Length: <= SavedCommand.LongestName, Text.Length: > 0 and <= SavedCommand.LongestText } && c.Id != Guid.Empty
        && c.Text == TerminalText.OneLine(c.Text) && c.Name == TerminalText.OneLine(c.Name);

    public void Save(IReadOnlyList<SavedCommand> list)
    {
        if (list.Count > Most) throw new GraftException(Phrase.Of($"There can be {MessageNumbers.Count(Most)} saved commands at most."));
        if (!list.All(IsUsable)) throw new ArgumentException("Not one line.", nameof(list));
        lock (gate)
        {
            // Never written over one that can't be read.
            Load();
            try { Files.WriteAtomic(Place, JsonSerializer.Serialize(list, Json)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The saved commands couldn’t be saved.") + " " + e.Message); }
        }
    }
}
