using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Whether and how a conversation goes on in a terminal. Refusal is why it can't, in words, and otherwise null.
/// Folder is where the terminal opens.</summary>
public sealed record ChatResume(string? Refusal, string Folder = "")
{
    /// Whose limits it uses, when that may surprise. Otherwise "". Always shown and never asked, because it can be so for most chats.
    public string Note { get; init; } = "";
    /// Only its folder is the trouble, so it can go on in another one.
    public bool NeedsFolder { get; init; }

    /// After a change this recent, a tool that says nothing about its open chats may still be writing.
    private static readonly TimeSpan Recent = TimeSpan.FromMinutes(5);

    /// With a chosen folder, that one takes the place of its own.
    public static ChatResume Of(Chat chat, string? chosen = null)
    {
        var app = Providers.Label(chat.Home.Provider);
        if (chat.Deleted is not null) return new("This conversation is deleted. Restore it first.");
        if (chat.OnlyRead is { } why) return new(why);
        if (chat.Home.IsPlace) return new("This conversation is in an added folder, which belongs to no account here, so OmniGraft can’t continue it.");
        if (chat.Home.LimitsOnly) return new("OmniGraft only shows the limits of this account, so it can’t continue its conversations.");
        if (!IsId(chat.Id)) return new($"{app} gave this conversation an ID that OmniGraft doesn’t know, so it can’t be continued here.");
        if (chat.Archived && chat.Home.Provider == Provider.ChatGpt) return new("This conversation is archived. Take it out of the archive in ChatGPT first.");
        // Antigravity's command has no way to say it.
        var can = chat.Home.Provider != Provider.Antigravity;
        if (chosen is not null)
            return !can ? new("Antigravity continues a conversation only in its own folder.")
                : IsHere(chosen) ? new(null, chosen) { Note = NoteOf(chat) } : new($"{chosen} isn’t a folder on a drive of this PC.") { NeedsFolder = true };
        if (chat.Folder.Length == 0) return new("The folder of this conversation isn’t recorded, so it can’t be continued here.") { NeedsFolder = can };
        // An agent's own copy of a project may be gone, and the project still there.
        var folders = chat.Home.Provider == Provider.Claude ? new[] { chat.Folder, chat.Project } : [chat.Folder];
        if (folders.FirstOrDefault(IsHere) is { } folder) return new(null, folder)
        { Note = NoteOf(chat) };
        return new ChatResume(folders.All(IsElsewhere) ? $"{chat.Folder} isn’t on a drive of this PC, so the conversation can’t be continued here."
            : $"{chat.Folder} isn’t there any more, so the conversation can’t be continued.") { NeedsFolder = can };
    }

    /// Claude Code finds a chat by its ID only in the folder it is kept under, and else needs the path of its record. The other tools find it anywhere.
    public static bool IsKeptUnder(Chat chat, string folder) => chat.Home.Provider != Provider.Claude
        || string.Concat(Files.Full(folder).Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Equals(Path.GetFileName(Path.GetDirectoryName(chat.File)), StringComparison.OrdinalIgnoreCase);

    /// Antigravity's command can't begin a copy.
    public static bool CanCopy(Provider provider) => provider != Provider.Antigravity;

    /// The arguments that continue a chat in whatever folder the tool is started. As a copy, the tool begins a new chat with
    /// what was said so far, and the old one stays as it is.
    public static IReadOnlyList<string> FromAnywhere(Account account, string id, bool copy = false)
    {
        if (!IsId(id)) throw new GraftException("That isn’t the ID of a conversation.");
        if (copy && !CanCopy(account.Provider)) throw new GraftException("Antigravity can’t continue a conversation as a copy.");
        if (copy) return account.Provider == Provider.Claude ? [.. FromAnywhere(account, id), "--fork-session"] : ["fork", id];
        if (account.Provider != Provider.Claude) return Arguments(new Chat(account, id, "", "", "", default));
        return ["--resume", ClaudeChats.FileOf(account, id) ?? throw new GraftException("This account has no conversation with that ID.")];
    }

    public static string NoteOf(Chat chat) => chat.ListedBy is not { } other ? ""
        : $"The Claude app of “{NameOf(other)}” lists this conversation, but “{NameOf(chat.Home)}” holds it, and its limits are used.";

    /// The account as it is called now. It may have been renamed since the list was read, and another one may have its old name.
    public static Account Current(Chat chat, IEnumerable<Account> accounts) => accounts.FirstOrDefault(a => a.Provider == chat.Home.Provider
            && (chat.Home.IsDefault ? a.IsDefault : !a.IsDefault && a.HomeDir is { } now && chat.Home.HomeDir is { } then && Files.Same(now, then)))
        ?? throw new GraftException("The account of this conversation isn’t in OmniGraft any more, so it can’t be continued.");

    /// What the tool's own command needs. The ID goes through a command line, so nothing but a plain one is let through.
    public static IReadOnlyList<string> Arguments(Chat chat)
    {
        if (!IsId(chat.Id)) throw new GraftException("The ID of this conversation can’t be used in a command.");
        return chat.Home.Provider switch
        {
            Provider.Claude => ["--resume", chat.Id],
            Provider.ChatGpt => ["resume", chat.Id],
            _ => ["--conversation", chat.Id],
        };
    }

    internal static bool IsId(string id) => Guid.TryParseExact(id, "D", out _) && id.All(c => char.IsAsciiHexDigit(c) || c == '-');

    /// Another PC isn't even asked, because Windows would sign in there.
    private static bool IsElsewhere(string folder)
    {
        if (folder.Length < 3 || !char.IsAsciiLetter(folder[0]) || folder[1] != ':' || folder[2] is not ('\\' or '/')) return true;
        try { return new DriveInfo(folder[..1]).DriveType == DriveType.Network; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return true; }
    }

    private static bool IsHere(string folder) => !IsElsewhere(folder) && Directory.Exists(folder);

    /// Why continuing it may be a bad idea now, or null. Two programs that write to one conversation can lose parts of it.
    public static string? Caution(Chat chat, DateTimeOffset now) => Caution(chat, now, account =>
    {
        // Windows doesn't always say. Asking once too often does no harm.
        try { return Running.Find(account) is not null; }
        catch (GraftException) { return true; }
    });

    internal static string? Caution(Chat chat, DateTimeOffset now, Func<Account, bool> isOpen)
    {
        const string harm = "If it goes on in two places at once, parts of it can be lost.";
        var app = Providers.Label(chat.Home.Provider);
        if (chat.Home.Provider == Provider.Claude) return IsOpenInClaude(chat) == true ? $"This conversation is open in Claude Code now. {harm}" : null;
        if (Changed(chat) is { } at && now - at < Recent) return $"This conversation was changed a moment ago and may still be open. {harm}";
        // These two don't say which conversations they have open.
        return isOpen(chat.Home) ? $"{app} is open and may have this conversation open too. {harm}" : null;
    }

    private static string NameOf(Account account) => account.IsDefault ? "Default" : account.Name;

    private static DateTimeOffset? Changed(Chat chat)
    {
        try { return File.Exists(chat.File) ? File.GetLastWriteTimeUtc(chat.File) : chat.Last; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return chat.Last; }
    }

    /// Claude Code keeps a small file for each session that runs, named by its process. The files beside them that end in .key are never opened.
    /// Null when that can't be told.
    internal static bool? IsOpenInClaude(Chat chat)
    {
        var folder = Path.Combine(TokenRecords.Home(chat.Home), "sessions");
        var unknown = false;
        try
        {
            // Older versions, and those that never ran here, have none. Then only its age tells.
            if (!Directory.Exists(folder)) return Changed(chat) is { } at && DateTimeOffset.UtcNow - at < Recent ? null : false;
            foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
            {
                if (!Path.GetFileNameWithoutExtension(file).All(char.IsAsciiDigit)) continue;
                if (JsonFields.ReadFile(file) is not { } session)
                {
                    if (File.Exists(file) && (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var its) || Runs(its, null))) unknown = true;
                    continue;
                }
                if (!chat.Id.Equals(session.Field("sessionId").Text(), StringComparison.OrdinalIgnoreCase)) continue;
                if (session.Field("pid") is not { ValueKind: JsonValueKind.Number }) unknown = true;
                if (session.Field("pid") is { ValueKind: JsonValueKind.Number } pid && pid.TryGetInt32(out var id) && Runs(id, session.Field("procStart").Text())) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return unknown ? null : false;
    }

    /// Windows gives the number of a program that ended to another one, so its start has to be the same too.
    private static bool Runs(int id, string? started)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !long.TryParse(started, out var at) || process.StartTime.ToFileTimeUtc() == at;
        }
        catch (ArgumentException) { return false; }
        // It runs, but Windows doesn't say since when.
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return e is Win32Exception; }
    }

    /// Which account's Claude app lists a chat when that isn't the one whose folder holds it. Read once, when the first chat is asked about.
    public static Func<Chat, Account?> WhoLists(IReadOnlyList<Account> accounts)
    {
        var apps = accounts.Where(a => a is { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false }).ToList();
        var lists = new Lazy<List<(Account Account, Dictionary<string, (string? Title, bool Archived)> Chats)>>(() => [.. apps.Select(a => (a, ClaudeChats.InApp(a)))]);
        return chat =>
        {
            if (chat.Home.Provider != Provider.Claude || chat.Home.IsPlace || chat.Home.IsExport) return null;
            var by = lists.Value.Where(l => l.Chats.ContainsKey(chat.Id)).Select(l => l.Account).ToList();
            // One with a record of its own lists that, such as one it was copied from.
            return by.Any(a => a.Name == chat.Home.Name) ? null : by.FirstOrDefault(a => !HasOwn(a, chat.Id));
        };

        static bool HasOwn(Account account, string id)
        {
            try { return ClaudeChats.Has(account, id); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }
}
