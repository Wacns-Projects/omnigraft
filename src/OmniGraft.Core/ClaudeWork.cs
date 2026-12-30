using System.Security;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Whether anything of Claude is at work on this PC, before all its windows are closed for an update that nobody watches.
/// It is stricter than the list of agents: whatever can't be told counts as work.</summary>
public static class ClaudeWork
{
    /// A session can set itself an alarm of up to an hour, and is lost when its window closes before that.
    public static readonly TimeSpan SilentFor = TimeSpan.FromMinutes(65);
    /// A record that can't be read says nothing about its session. One this old is a leftover.
    private static readonly TimeSpan Leftover = TimeSpan.FromDays(2);

    /// Looks at the sessions of Claude Code, also in terminals, and at the tasks of Cowork. A chat in the window leaves no trace that could be read.
    /// Closed: null until the first account is being closed. From then on sessions write down their end, so only those that work at this moment count,
    /// and so do the last steps of the tasks in a closed window. In one that is still open, a step means that a task has begun.
    public static bool IsGoing(IEnumerable<Account> accounts, DateTimeOffset now, IReadOnlyCollection<Account>? closed = null)
    {
        try
        {
            var its = accounts.Where(a => a.Provider == Provider.Claude).ToList();
            return IsGoing(its.Where(a => !Wsl.IsPath(a.HomeDir)).Select(TokenRecords.Home).Append(Usage.DefaultClaudeHome),
                its.Where(a => !a.LimitsOnly).Select(Window).Append(Usage.DefaultClaudeData()).Except((closed ?? []).Where(a => a.Provider == Provider.Claude).Select(Window), StringComparer.OrdinalIgnoreCase),
                now, StoppedWatch.StartOf, closing: closed is not null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or GraftException) { return true; }
    }

    private static string Window(Account account) => account.DataDir ?? Usage.DefaultClaudeData();

    internal static bool IsGoing(IEnumerable<string> homes, IEnumerable<string> windows, DateTimeOffset now, Func<int, DateTimeOffset?> startOf, bool closing = false)
    {
        try { return homes.Distinct(StringComparer.OrdinalIgnoreCase).Any(h => HasSession(h, now, startOf, closing)) || windows.Distinct(StringComparer.OrdinalIgnoreCase).Any(w => HasTask(w, now)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return true; }
    }

    private static bool HasSession(string home, DateTimeOffset now, Func<int, DateTimeOffset?> startOf, bool closing)
    {
        var folder = new DirectoryInfo(Path.Combine(home, "sessions"));
        if (!folder.Exists) return false;
        foreach (var file in folder.EnumerateFiles("*.json"))
        {
            if (JsonFields.ReadFile(file.FullName) is not { ValueKind: JsonValueKind.Object } about)
            {
                file.Refresh();
                // It can have ended just now.
                if (file.Exists && now - file.LastWriteTimeUtc < Leftover) return true;
                continue;
            }
            // Those in Linux or a container aren't closed with a window here.
            if (about.Field("pidDomain").Text() is { } domain && !domain.StartsWith("win32", StringComparison.OrdinalIgnoreCase)) continue;
            if (IsSpare(about)) continue;
            var changed = new[] { "statusUpdatedAt", "updatedAt", "promptedAt", "startedAt" }.Select(n => about.Field(n).Number()).Where(n => n is > 0 and < 1e14)
                .Select(n => DateTimeOffset.FromUnixTimeMilliseconds((long)n!.Value)).DefaultIfEmpty(file.LastWriteTimeUtc).Max();
            // A file can outlive its process, whose number another one may have by now.
            if (about.Field("pid").Number() is > 0 and < int.MaxValue and var id && (startOf((int)id) is not { } started || started > changed + TimeSpan.FromSeconds(5))) continue;
            if (about.Field("status").Text() != "idle" || !closing && now - changed < SilentFor) return true;
        }
        return false;
    }

    /// Prepared for later, or at work for Claude Code itself.
    internal static bool IsSpare(JsonElement about) => about.Field("spare") is { ValueKind: JsonValueKind.True } || about.Field("parkedJobId").Text() is { Length: > 0 } || about.Field("kind").Text() is "daemon" or "daemon-worker";

    /// Cowork writes down each step of a task as it goes.
    private static bool HasTask(string window, DateTimeOffset now)
    {
        var folder = new DirectoryInfo(Path.Combine(window, "local-agent-mode-sessions"));
        return folder.Exists && folder.EnumerateFiles("*.jsonl", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint })
            .Any(f => now - f.LastWriteTimeUtc < SilentFor);
    }
}
