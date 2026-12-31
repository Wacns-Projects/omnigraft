using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>Puts a conversation of Claude Code into the Claude app's own list, or takes it out of the app's archive. The app reads the list when it starts and writes it while it is open.</summary>
internal static class ClaudeList
{
    /// The list has to be there: the app makes its folder for whoever is signed in.
    public static bool CanShow(Chat chat) => chat is { Home: { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false }, OnlyRead: null, Helper: null, Deleted: null, IsKeptCopy: false, ListedBy: null }
        && (chat.MissesInClaude && Path.IsPathFullyQualified(chat.Folder) || chat.Archived);

    public static void Show(Chat chat, Func<Account, bool> isOpen)
    {
        if (isOpen(chat.Home)) throw new GraftException(Phrase.Of("The Claude app of this account is open. Quit it first, as it reads its list only when it starts."));
        if (!File.Exists(chat.File)) throw new GraftException(Phrase.Of("This conversation isn't there any more."));
        var its = ClaudeChats.Entries(chat.Home).Where(e => Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(e.File))) is { } list && Path.GetFileName(list) == ClaudeChats.Lists[0]).ToList();
        if (its.Where(e => e.Id.Equals(chat.Id, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } there)
        {
            foreach (var (file, _, _) in there)
                if (JsonNode.Parse(File.ReadAllBytes(file)) is JsonObject entry && entry["isArchived"] is JsonValue old && old.TryGetValue(out bool isArchived) && isArchived)
                {
                    entry["isArchived"] = false;
                    Files.WriteAtomic(file, entry.ToJsonString());
                }
            return;
        }
        // Beside the newest one, which is of whoever is signed in now.
        var folder = its.Select(e => new FileInfo(e.File)).MaxBy(f => f.LastWriteTimeUtc)?.DirectoryName ?? throw new GraftException(Phrase.Of("The Claude app has no list for this account yet. Begin one conversation in its Code tab first."));
        if (!Directory.Exists(chat.Folder)) throw new GraftException(Phrase.Of("The folder of this conversation isn’t there any more, so the Claude app couldn’t open it."));
        var id = "local_" + Guid.NewGuid().ToString("D");
        var made = new JsonObject
        {
            ["sessionId"] = id, ["cliSessionId"] = chat.Id, ["cwd"] = chat.Folder, ["originCwd"] = chat.Folder,
            ["createdAt"] = (chat.Started ?? chat.Last).ToUnixTimeMilliseconds(), ["lastActivityAt"] = chat.Last.ToUnixTimeMilliseconds(),
            ["title"] = chat.EnglishTitle, ["isArchived"] = false,
            // It asks for everything, whatever was allowed in the command.
            ["permissionMode"] = "default", ["alwaysAllowedReasons"] = new JsonArray(), ["sessionPermissionUpdates"] = new JsonArray(), ["fromCliTranscript"] = true,
        };
        Files.WriteAtomic(Path.Combine(folder, id + ".json"), made.ToJsonString());
    }
}
