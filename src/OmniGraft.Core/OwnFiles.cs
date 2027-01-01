using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What OmniGraft keeps in its own folder. Only Logs and Leftovers can be deleted.</summary>
public enum OwnKind { Kept, Deleted, Exports, Counts, Lists, Backups, Speech, Logs, Leftovers, Other, Unmatched, Notices, Dictations }

/// <summary>Tells OmniGraft's own files apart. The folders of accounts are not part of it, except those that couldn't be matched to one.</summary>
internal static partial class OwnFiles
{
    public static readonly IReadOnlyList<OwnKind> Deletable = [OwnKind.Logs, OwnKind.Leftovers];

    /// Where OmniGraft writes single files through Files.WriteAtomic. The folders with conversations look after themselves.
    public static readonly IReadOnlyList<string> Places = ["", "tokens", "history", "checks", "backups"];

    /// What the person made or chose. The health check looks whether each can be read.
    internal static readonly string[] Lists = ["accounts.json", "settings.json", "starts.json", "subscriptions.json", "conversations.json", HarmlessSecrets.FileName, "marks.json", "projects.json", ProjectNotes.FileName, SettingSets.FileName, ApiServices.FileName, PlannedWorks.FileName, OwnAgents.FileName, TaskBoard.FileName, AskedWorks.FileName, SavedCommands.FileName, OtherPcs.FileName, Phones.FileName, SkillOrigins.FileName, OwnFigures.FileName, Metrics.FileName, "tags.json", "tokens.json", "sync.json", "defaults.json", "terminal.json", "short-commands.json", NewerApps.Accounts, NewerApps.Defaults, NewerApps.Projects];

    /// Of a file with these names below OmniGraft's folder. What isn't known is Other, and stays.
    public static OwnKind KindOf(string[] names, DateTime writtenUtc, DateTime nowUtc)
    {
        if (names.Length <= 2 && Places.Contains(names.Length == 1 ? "" : names[0], StringComparer.OrdinalIgnoreCase) && Unfinished().IsMatch(names[^1]) && nowUtc - writtenUtc > TimeSpan.FromDays(1)) return OwnKind.Leftovers;
        if (names.Length == 1)
            return names[0].ToLowerInvariant() switch
            {
                // The first two are from before there was one log for everything.
                "usage-log.txt" or "usage-log.old.txt" or ProblemLog.FileName or ProblemLog.OldName => OwnKind.Logs,
                var name when Lists.Contains(name) => OwnKind.Lists,
                "wallpaper.jpg" => OwnKind.Lists,
                // It has a button of its own to clear it, under Notifications.
                "notices.jsonl" => OwnKind.Notices,
                // Under Dictation, one or all.
                PastDictations.FileName => OwnKind.Dictations,
                // The last figures of each account, in limits.json, are read anew with the next check.
                _ => OwnKind.Other,
            };
        return names[0].ToLowerInvariant() switch
        {
            "kept" => OwnKind.Kept, "deleted" => OwnKind.Deleted, "exports" => OwnKind.Exports, "tokens" or "history" => OwnKind.Counts,
            "hooks" => OwnKind.Backups, "backups" or AccountPictures.FolderName or ToolSets.FolderName or AssistantMemory.FolderName or OtherAssistants.BackupName => OwnKind.Lists, "speech" => OwnKind.Speech, "profiles" => OwnKind.Unmatched, _ => OwnKind.Other,
        };
    }

    [GeneratedRegex(@"^.+\.[0-9a-f]{32}\.tmp$", RegexOptions.IgnoreCase)] private static partial Regex Unfinished();
}
