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
    /// How long its cached text is still kept, if that is known.
    public PromptCache? Cache { get; init; }
    /// Only its folder is the trouble, so it can go on in another one.
    public bool NeedsFolder { get; init; }

    /// After a change this recent, a tool that says nothing about its open chats may still be writing.
    private static readonly TimeSpan Recent = TimeSpan.FromMinutes(5);

    /// The same, and how long its cached text is kept, for which the end of its record is read.
    public static ChatResume WithCache(Chat chat, string? chosen = null) => Of(chat, chosen) is var its && its.Refusal is null ? its with { Cache = PromptCacheReader.Of(chat) } : its;

    /// With a chosen folder, that one takes the place of its own.
    public static ChatResume Of(Chat chat, string? chosen = null)
    {
        var app = Providers.Label(chat.Home.Provider);
        if (chat.Deleted is not null) return new(Phrase.Of("This conversation is deleted. Restore it first."));
        if (chat.OnlyRead is { } why) return new(why);
        if (chat.Home.IsPlace) return new(Phrase.Of("This conversation is in an added folder, which belongs to no account here, so OmniGraft can’t continue it."));
        if (chat.Home.LimitsOnly) return new(Phrase.Of("OmniGraft only shows the limits of this account, so it can’t continue its conversations."));
        if (!IsIdOf(chat.Home.Provider, chat.Id)) return new(Phrase.Of($"{app} gave this conversation an ID that OmniGraft doesn’t know, so it can’t be continued here."));
        if (chat.Archived && chat.Home.Provider == Provider.ChatGpt) return new(Phrase.Of("This conversation is archived. Take it out of the archive in ChatGPT first."));
        var can = CanMove(chat.Home.Provider);
        if (chosen is not null)
            return !can ? new(Phrase.Of($"{app} continues a conversation only in its own folder."))
                : IsHere(chosen) ? new(null, chosen) { Note = NoteOf(chat) } : new(Phrase.Of($"{chosen} isn’t a folder on a drive of this PC.")) { NeedsFolder = true };
        if (chat.Folder.Length == 0) return new(Phrase.Of("The folder of this conversation isn’t recorded, so it can’t be continued here.")) { NeedsFolder = can };
        // An agent's own copy of a project may be gone, and the project still there.
        var folders = chat.Home.Provider == Provider.Claude ? new[] { chat.Folder, chat.Project } : [chat.Folder];
        if (folders.FirstOrDefault(IsHere) is { } folder) return new(null, folder)
        { Note = NoteOf(chat) };
        return new ChatResume(folders.All(StartFolder.IsElsewhere) ? Phrase.Of($"{chat.Folder} isn’t on a drive of this PC, so the conversation can’t be continued here.")
            : Phrase.Of($"{chat.Folder} isn’t there any more, so the conversation can’t be continued.")) { NeedsFolder = can };
    }

    /// Claude Code finds a chat by its ID only in the folder it is kept under, and else needs the path of its record. The other tools find it anywhere.
    public static bool IsKeptUnder(Chat chat, string folder) => chat.Home.Provider != Provider.Claude
        || string.Concat(Files.Full(folder).Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Equals(Path.GetFileName(Path.GetDirectoryName(chat.File)), StringComparison.OrdinalIgnoreCase);

    /// Whether it can go on in another folder. Kimi refuses that, Antigravity has no way to say it, and of Grok it isn’t known.
    public static bool CanMove(Provider provider) => provider is Provider.Claude or Provider.ChatGpt;

    /// Antigravity's command can't begin a copy.
    public static bool CanCopy(Provider provider) => provider != Provider.Antigravity;

    /// The arguments that continue a chat in whatever folder the tool is started. As a copy, the tool begins a new chat with
    /// what was said so far, and the old one stays as it is.
    public static IReadOnlyList<string> FromAnywhere(Account account, string id, bool copy = false)
    {
        if (!IsIdOf(account.Provider, id)) throw new GraftException(Phrase.Of("That isn’t the ID of a conversation."));
        if (copy && !CanCopy(account.Provider)) throw new GraftException(Phrase.Of($"{Providers.Label(account.Provider)} can’t continue a conversation as a copy here."));
        // Kimi only makes it, and has to be started with it then. See KimiFork.
        if (copy) return account.Provider is Provider.Claude or Provider.Grok ? [.. FromAnywhere(account, id), "--fork-session"] : ["fork", id];
        if (account.Provider != Provider.Claude) return Arguments(new Chat(account, id, "", "", "", default));
        return ["--resume", ClaudeChats.FileOf(account, id) ?? throw new GraftException(Phrase.Of("This account has no conversation with that ID."))];
    }

    /// The same as another account of Claude, whose limits are then used. The path is what makes that work: by its ID, Claude Code finds a chat only
    /// in the folder of the account it runs as. What is added goes to the record where it is, so the tokens count for the account that holds it.
    public static IReadOnlyList<string> FromAnywhere(Account holder, string id, Account signer)
    {
        if (!AppParts.CanResumeAsAnother(holder.Provider) || signer.Provider != holder.Provider) throw new GraftException(Phrase.Of("Only Claude can continue a conversation as another account."));
        var arguments = FromAnywhere(holder, id);
        // It would be hard to say which of the two is meant, or open.
        if (DeletedChats.HasOther(id, arguments[1], TokenRecords.Home(signer))) throw new GraftException(Phrase.Of($"“{NameOf(signer)}” has a copy of this conversation of its own. Continue that one."));
        return arguments;
    }

    public static string NoteOf(Chat chat) => chat.ListedBy is not { } other ? ""
        : Phrase.Of($"The Claude app of “{NameOf(other)}” lists this conversation, but “{NameOf(chat.Home)}” holds it, and its limits are used.");

    /// The account as it is called now. It may have been renamed since the list was read, and another one may have its old name.
    public static Account Current(Chat chat, IEnumerable<Account> accounts) => Current(chat.Home, accounts);

    public static Account Current(Account account, IEnumerable<Account> accounts) => accounts.FirstOrDefault(a => a.Provider == account.Provider
            && (account.IsDefault ? a.IsDefault : !a.IsDefault && a.HomeDir is { } now && account.HomeDir is { } then && Files.Same(now, then)))
        ?? throw new GraftException(Phrase.Of("The account of this conversation isn’t in OmniGraft any more, so it can’t be continued."));

    /// What the tool's own command needs. The ID goes through a command line, so nothing but a plain one is let through.
    public static IReadOnlyList<string> Arguments(Chat chat)
    {
        if (!IsIdOf(chat.Home.Provider, chat.Id)) throw new GraftException(Phrase.Of("The ID of this conversation can’t be used in a command."));
        return chat.Home.Provider switch
        {
            Provider.Claude => ["--resume", chat.Id],
            Provider.ChatGpt => ["resume", chat.Id],
            Provider.Kimi => ["--session", chat.Id],
            Provider.Grok => ["--resume", chat.Id],
            _ => ["--conversation", chat.Id],
        };
    }

    /// The conversation that omnigraft resume goes on with in this folder. File is what FromAnywhere gave, for whoever is asked whether it is open.
    /// Antigravity finds one anywhere, also one that isn't in the list here or whose folder isn't recorded, so nothing is refused there.
    public static Chat ForCommand(Account account, string id, string file, string folder) => account.Provider is Provider.Kimi or Provider.Grok ? In(account, id, folder) : new(account, id, file, "", "", default);

    /// The conversation of an app that isn't known to move one, for a command that is typed in this folder. The window opens its folder itself.
    public static Chat In(Account account, string id, string folder)
    {
        var chat = ChatFiles.List(account, default).Chats.FirstOrDefault(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? throw new GraftException(Phrase.Of("OmniGraft found no conversation with that ID in this account."));
        var found = Of(chat);
        if (found.Refusal is { } refusal) throw new GraftException(refusal);
        return Files.Same(found.Folder, folder) ? chat : throw new GraftException(Phrase.Of($"{Providers.Label(account.Provider)} continues a conversation only in its own folder. Go to {found.Folder} first."));
    }

    /// Kimi puts a word before it.
    internal static bool IsIdOf(Provider app, string id) => app != Provider.Kimi ? IsId(id) : id.StartsWith("session_", StringComparison.OrdinalIgnoreCase) && IsId(id[8..]);

    internal static bool IsId(string id) => Guid.TryParseExact(id, "D", out _) && id.All(c => char.IsAsciiHexDigit(c) || c == '-');

    private static bool IsHere(string folder) => StartFolder.IsOnDrive(folder) && Directory.Exists(folder);

    /// Why continuing it may be a bad idea now, or null. Two programs that write to one conversation can lose parts of it.
    /// Any of the accounts can have a conversation of Claude open.
    public static string? Caution(Chat chat, DateTimeOffset now, IEnumerable<Account> accounts) => Caution(chat, now, account =>
    {
        // Windows doesn't always say. Asking once too often does no harm.
        try { return Running.Find(account) is not null; }
        catch (GraftException) { return true; }
    }, accounts);

    internal static string? Caution(Chat chat, DateTimeOffset now, Func<Account, bool> isOpen, IEnumerable<Account>? accounts = null)
    {
        var harm = Phrase.Of("If it goes on in two places at once, parts of it can be lost.");
        var app = Providers.Label(chat.Home.Provider);
        if (chat.Home.Provider == Provider.Claude) return IsOpenInClaude(chat, accounts) switch
        {
            true => $"{Phrase.Of("This conversation is open in Claude Code now.")} {harm}",
            null => $"{Phrase.Of("OmniGraft can’t tell whether this conversation is open in Claude Code.")} {harm}",
            false => null,
        };
        if (Changed(chat) is { } at && now - at < Recent) return $"{Phrase.Of("This conversation was changed a moment ago and may still be open.")} {harm}";
        // These don't say which conversations they have open.
        return isOpen(chat.Home) ? $"{Phrase.Of($"{app} is open and may have this conversation open too.")} {harm}" : null;
    }

    private static string NameOf(Account account) => account.IsDefault ? Phrase.Of("Default", "an account") : account.Name;

    private static DateTimeOffset? Changed(Chat chat)
    {
        try { return File.Exists(chat.File) ? File.GetLastWriteTimeUtc(chat.File) : chat.Last; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return chat.Last; }
    }

    /// Claude Code keeps a small file for each session that runs, named by its process. The files beside them that end in .key are never opened.
    /// Null when that can't be told.
    /// It says so in the folder of the account it runs as, which needn't be the one that holds the conversation.
    internal static bool? IsOpenInClaude(Chat chat, IEnumerable<Account>? accounts = null)
    {
        var home = TokenRecords.Home(chat.Home);
        var others = (accounts ?? (chat.ListedBy is { } other ? [other] : [])).Where(a => a is { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false })
            .Select(TokenRecords.Home).Where(h => !Files.Same(h, home)).Distinct(StringComparer.OrdinalIgnoreCase);
        var unknown = false;
        // One with a record of its own by the same ID has that one open.
        foreach (var open in others.Where(h => !DeletedChats.HasOther(chat.Id, chat.File, h)).Select(h => IsOpenIn(h, chat, isHolder: false)).Prepend(IsOpenIn(home, chat, isHolder: true)))
        {
            if (open == true) return true;
            unknown |= open is null;
        }
        return unknown ? null : false;
    }

    // Older versions, and those that never ran here, have no such folder. Then only its age tells, and nothing for an account that doesn't hold it.
    private static bool? IsOpenIn(string home, Chat chat, bool isHolder) =>
        HasOpen(home, id => chat.Id.Equals(id, StringComparison.OrdinalIgnoreCase), isHolder && Changed(chat) is { } at && DateTimeOffset.UtcNow - at < Recent ? null : false);

    /// Whether a session of Claude Code that runs from this folder has such a conversation open.
    private static bool? HasOpen(string home, Func<string, bool> isIt, bool? withoutFolder)
    {
        var folder = Path.Combine(home, "sessions");
        var unknown = false;
        try
        {
            if (!Directory.Exists(folder)) return withoutFolder;
            foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
            {
                if (!Path.GetFileNameWithoutExtension(file).All(char.IsAsciiDigit)) continue;
                var found = JsonFields.ReadFile(file);
                if (found is null)
                {
                    // It may just be written.
                    Thread.Sleep(50);
                    found = JsonFields.ReadFile(file);
                }
                if (found is not { } session)
                {
                    if (File.Exists(file) && (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var its) || RunsSince(its, File.GetLastWriteTimeUtc(file)))) unknown = true;
                    continue;
                }
                if (session.Field("sessionId").Text() is not { } said || !isIt(said)) continue;
                if (session.Field("pid") is not { ValueKind: JsonValueKind.Number }) unknown = true;
                if (session.Field("pid") is { ValueKind: JsonValueKind.Number } pid && pid.TryGetInt32(out var id) && Runs(id, session.Field("procStart").Text())) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return unknown ? null : false;
    }

    /// An account that has a conversation of another one open mustn't get a record of its own by that ID. It would hide which of the two is open.
    internal static void RefuseIfRunFrom(string home, string id) => RefuseIfRunFrom(home, [id + ".jsonl"]);

    /// The same for all records that are new there. A conversation can begin in the record of another one, which comes along.
    internal static void RefuseIfRunFrom(string home, IEnumerable<string> records)
    {
        var ids = records.Where(r => r.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (HasOpen(home, ids.Contains, false) != false)
            throw new GraftException(Phrase.Of("That account may have this conversation open in Claude Code now, from another account. Close it there first."));
    }

    /// The account whose sessions don't say whether they have this conversation open, for a message.
    internal static string WhereUnclear(Chat chat, IEnumerable<Account>? accounts) => NameOf((accounts ?? []).FirstOrDefault(a => a is { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false }
        && !Files.Same(TokenRecords.Home(a), TokenRecords.Home(chat.Home)) && !DeletedChats.HasOther(chat.Id, chat.File, TokenRecords.Home(a)) && IsOpenIn(TokenRecords.Home(a), chat, isHolder: false) is null) ?? chat.Home);

    /// Which account has a conversation open that only this one holds, or null. With isUnclear, which one's sessions don't say whether it has.
    internal static Account? UserOf(Account holder, IEnumerable<Account> accounts, bool isUnclear = false) => !AppParts.CanResumeAsAnother(holder.Provider) ? null
        : accounts.FirstOrDefault(a => a is { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false } && !Files.Same(TokenRecords.Home(a), TokenRecords.Home(holder))
            && HasOpen(TokenRecords.Home(a), id => IsId(id) && ClaudeChats.Has(holder, id) && !ClaudeChats.Has(a, id), false) == (isUnclear ? null : true));

    /// A file that is older than the program was left by an earlier one with the same number.
    private static bool RunsSince(int id, DateTime written)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.StartTime.ToUniversalTime() <= written.AddSeconds(5);
        }
        catch (ArgumentException) { return false; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return e is Win32Exception; }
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
