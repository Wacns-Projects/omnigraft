using System.Collections.Concurrent;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the record of a Claude reply says about where it was made. Unread is from a count of before this was kept, and stands for all other apps.</summary>
public enum UseOrigin : byte { Unread, App, Other, Unsaid }

/// <summary>A chat in the list of a Claude app's window. Person is the mark of the sign-in whose list it is, as in ClaudeLogin.Who, or null when the folders don't say.
/// IsAgent is for the list of the app's own agents, and IsAdopted for a chat that was taken over from elsewhere.</summary>
public sealed record ListedChat(string Id, string? Person, bool IsAgent = false, bool IsAdopted = false);

/// <summary>Whose the replies in Claude's chat records are, chat by chat. A record doesn't name its sign-in, but each window of the Claude app lists the chats of its Code tab and its agents in its own
/// data folder, in a folder for each account and organisation. So this also holds for a window that is paused, signed out or signed in as somebody else now, and wherever the record lies.
/// That a chat is in no list says nothing: it can have been deleted there, or be of an entry that was removed. While a list isn't whole, no chat is certain, as the missing part can have it too.</summary>
public sealed class ChatOwners(IEnumerable<ListedChat> listed, bool isWhole = true)
{
    public static readonly ChatOwners None = new([]);

    private readonly ILookup<string, ListedChat> chats = listed.Distinct().ToLookup(c => c.Id, StringComparer.OrdinalIgnoreCase);

    /// Whether the folders of such a list are named as expected. That is certain once the person looked for is found in one.
    private bool IsKnownIn(bool agents, string person) => (agents ? inAgents : inCode).GetOrAdd(person, p => chats.Any(g => g.Any(c => c.IsAgent == agents && c.Person == p)));
    private readonly ConcurrentDictionary<string, bool> inAgents = [], inCode = [];

    /// Person is the mark of the app's sign-in that is asked about. Claude Code's own sign-in names nobody, so for it, for what it wrote and for what it may have written nothing can be told.
    public Whose Of(string? person, TokenUse use)
    {
        if (!isWhole || person is null || use.Origin != UseOrigin.App) return Whose.Unknown;
        Whose? all = null;
        // A reply can stand in several chats, and a chat in several lists. Then all have to agree.
        foreach (var id in use.Also is { } also ? also.Split('\n').Prepend(use.Session) : [use.Session])
        {
            if (!chats.Contains(id)) return Whose.Unknown;
            foreach (var chat in chats[id])
            {
                var its = chat.Person is null || chat.IsAdopted ? Whose.Unknown
                    : chat.Person == person ? Whose.Theirs : IsKnownIn(chat.IsAgent, person) ? Whose.Another : Whose.Unknown;
                if (its == Whose.Unknown || all is not null && all != its) return Whose.Unknown;
                all = its;
            }
        }
        return all ?? Whose.Unknown;
    }

    private static readonly ConcurrentDictionary<string, (long Changed, long Size, ListedChat? Chat)> read = new(StringComparer.OrdinalIgnoreCase);

    /// Looks at the lists of every Claude entry given, whether or not its limits are read. A file that can't be read now counts as it was read last. Only the ID and one mark of a chat are taken.
    public static ChatOwners Of(IEnumerable<Account> accounts)
    {
        var (found, isWhole) = (new List<ListedChat>(), true);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var account in accounts.Where(a => a is { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false }))
            foreach (var name in ClaudeChats.Lists)
                try
                {
                    var folder = new DirectoryInfo(Path.Combine(account.DataDir ?? Usage.DefaultClaudeData(), name));
                    if (!folder.Exists) continue;
                    foreach (var file in folder.EnumerateFiles("local_*.json", options))
                    {
                        var (changed, size) = (file.LastWriteTimeUtc.Ticks, file.Length);
                        if (!read.TryGetValue(file.FullName, out var known) || known.Changed != changed || known.Size != size)
                        {
                            // One that the app is writing now is looked at again.
                            if (Read(file, folder, name == ClaudeChats.Lists[1]) is { } chat) read[file.FullName] = known = (changed, size, chat);
                            // One that is damaged for good lists nothing, and must not stand in the way of every other chat.
                            else if (known.Chat is null && !CanOpen(file.FullName)) isWhole = false;
                        }
                        if (known.Chat is { } its) found.Add(its);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { isWhole = false; }
        return new(found, isWhole);
    }

    /// Also when it is gone by now, as it then lists nothing.
    private static bool CanOpen(string path)
    {
        try { using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return true; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static ListedChat? Read(FileInfo file, DirectoryInfo list, bool isAgent)
    {
        if (JsonFields.ReadFile(file.FullName) is not { } entry || entry.Field("cliSessionId").Text() is not { Length: > 0 } id) return null;
        // <account>\<organisation>\local_….json
        var person = Path.GetRelativePath(list.FullName, file.FullName).Split(Path.DirectorySeparatorChar) is [var who, var where, _] ? Usage.Whose(who, where) : null;
        return new(id, person, isAgent, entry.Field("adoptedFromOtherSurface") is { ValueKind: not (JsonValueKind.Null or JsonValueKind.False or JsonValueKind.Undefined) });
    }
}
