namespace OmniGraft.Core;

/// <summary>Copies conversations into another account of the same app, and shows those of ChatGPT again that its list lacks. The original is only read.</summary>
public sealed class ChatCopies(ICodexThreads? codex = null, Func<Provider, string, IReadOnlyList<string>, string?>? whyNotClosed = null, Func<Account, bool>? isOpen = null)
{
    private readonly Func<Account, bool> isOpen = isOpen ?? (a => { try { return Running.Find(a) is not null; } catch (GraftException) { return true; } });
    private readonly Func<Provider, string, IReadOnlyList<string>, string?> whyNotClosed = whyNotClosed ?? new OpenSessions().WhyNotClosed;
    private readonly ICodexThreads codex = codex ?? new CodexThreads();
    private const long LeaveFree = 1L << 30;

    /// Grok writes the ID of a session into many files, and can have it at xAI too.
    public static bool CanCopy(Chat chat) => AppParts.CanCopyChats(chat.Home.Provider) && DeletedChats.CanDelete(chat);
    public static bool CanTake(Account target, Chat chat) => target.Provider == chat.Home.Provider && target is { IsPlace: false, LimitsOnly: false, IsExport: false, IsPersonsFolder: false }
        && !Files.Same(Files.Real(TokenRecords.Home(target)), Files.Real(TokenRecords.Home(chat.Home)));
    public static bool CanShow(Chat chat) => ClaudeList.CanShow(chat) || chat.Home.Provider == Provider.ChatGpt && (chat.Archived || chat.IsUnlisted) && DeletedChats.CanDelete(chat);

    public int CopyAll(IReadOnlyList<Chat> chats, Account target, CancellationToken cancel, IReadOnlyList<Account>? accounts = null) => Copied(chats, target, chat => Copy(chat, target, cancel, accounts));

    /// One that another of them began in came along with that one, and isn't copied again.
    private static int Copied(IReadOnlyList<Chat> chats, Account target, Action<Chat> copy)
    {
        var there = chats.Where(c => IsIn(target, c)).Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return DeletedChats.Each(chats, chat => { if (there.Contains(chat.Id) || !IsIn(target, chat)) copy(chat); }, count => Phrase.Count(count, $"1 other was copied.", $"{MessageNumbers.Count(count):count} others were copied."));
    }

    private static bool IsIn(Account target, Chat chat)
    {
        try { return chat.Home.Provider switch { Provider.ChatGpt => CodexChats.Has(target, chat.Id), Provider.Kimi => KimiCopy.IsIn(target, chat.Id), _ => ClaudeChats.Has(target, chat.Id) }; }
        // Copying says what is wrong there.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public int ShowAll(IReadOnlyList<Chat> chats) => DeletedChats.Each(chats, chat =>
    {
        if (!CanShow(chat)) throw new GraftException(Phrase.Of("OmniGraft can’t show this conversation in its app."));
        if (chat.Home.Provider == Provider.Claude) ClaudeList.Show(chat, isOpen);
        else codex.Show(chat.Home, chat.Id, chat.Archived);
    }, count => Phrase.Count(count, $"1 other was shown.", $"{MessageNumbers.Count(count):count} others were shown."));

    /// With the accounts, it is noticed when another one has the conversation open.
    public void Copy(Chat chat, Account target, CancellationToken cancel, IReadOnlyList<Account>? accounts = null)
    {
        if (!CanCopy(chat) || !CanTake(target, chat)) throw new GraftException(Phrase.Of("OmniGraft can't copy this conversation to that account."));
        var (from, to, made) = (Files.Full(TokenRecords.Home(chat.Home)), Files.Full(TokenRecords.Home(target)), new List<string>());
        var isWhole = false;
        try
        {
            if (!File.Exists(chat.File)) throw new GraftException(Phrase.Of("This conversation isn't there any more."));
            if (!Directory.Exists(to)) throw new GraftException(Phrase.Of("That account has no folder yet. Open its app once first."));
            if (chat.Home.Provider == Provider.Kimi) { KimiCopy.Copy(chat, target, whyNotClosed, cancel); return; }
            var isCodex = chat.Home.Provider == Provider.ChatGpt;
            // The record comes first in it.
            var files = isCodex ? CodexChats.Together(chat, cancel) : DeletedChats.Together(chat);
            if (isCodex) CodexChats.RefuseIfOfAnother(chat.File, target);
            DeletedChats.RefuseIfInUse(chat, files, accounts);
            if (isCodex ? CodexChats.Has(target, chat.Id) : ClaudeChats.Has(target, chat.Id)) throw new GraftException(Phrase.Of("That account already has this conversation, so nothing was copied."));
            var items = files.Select(f => (From: f, To: Path.Combine(to, Path.GetRelativePath(from, f)), Written: File.GetLastWriteTimeUtc(f))).ToList();
            if (!isCodex) ChatResume.RefuseIfRunFrom(to, items.Where(i => !File.Exists(i.To)).Select(i => i.To));
            if (items.Any(i => DeletedChats.HasLink(Path.GetDirectoryName(i.From)!, from) || DeletedChats.HasLink(Path.GetDirectoryName(i.To)!, to) || File.GetAttributes(i.From).HasFlag(FileAttributes.ReparsePoint)))
                throw new GraftException(Phrase.Of("A folder of this conversation is a link to another place, so OmniGraft doesn't copy it."));
            if (!Files.HasRoom(to, items.Sum(i => new FileInfo(i.From).Length) + LeaveFree)) throw new GraftException(Phrase.Of("There is too little room on the disk to copy it."));
            var hashes = new Dictionary<string, string>();
            // The record goes last, because the tool finds the rest through it.
            foreach (var item in items.AsEnumerable().Reverse())
            {
                cancel.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(item.To)!);
                // Claude Code deletes old ones by the time of the file.
                if (DeletedChats.CopyWhole(item.From, item.To, isCodex ? item.Written : DateTime.UtcNow, item != items[0] ? null : its => { hashes[item.From] = its; RefuseIfChanged(); }) is { } hash) { made.Add(item.To); hashes[item.From] = hash; }
                else hashes[item.From] = DeletedChats.HashOf(item.To);
            }
            isWhole = true;
            if (isCodex)
                try { codex.TakeBack(target, files.Select(CodexChats.IdOf).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(), CodexChats.NameOf(chat)); }
                catch (GraftException e) { throw new GraftException(Phrase.Of($"The conversation is copied, but Codex didn't put it in its list. {e.Message}")); }

            // What was written to it meanwhile would be missing from the copy.
            void RefuseIfChanged()
            {
                DeletedChats.RefuseIfInUse(chat, files, accounts);
                if (hashes.Any(h => DeletedChats.HashOf(h.Key) != h.Value)) throw new GraftException(Phrase.Of("This conversation changed while it was being copied. Try again when it isn't in use."));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Files.IsInUse(e) ? Phrase.Of("Another program uses this conversation now, so it wasn't copied.") : Phrase.Of($"The conversation couldn't be copied. {e.Message}"));
        }
        finally
        {
            // Half of one would only be in the way. All of these were made just now.
            if (!isWhole)
                foreach (var file in made)
                    try { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
