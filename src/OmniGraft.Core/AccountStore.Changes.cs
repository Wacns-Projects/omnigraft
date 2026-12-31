namespace OmniGraft.Core;

/// <summary>What the person noted was changed by someone else since it was shown.</summary>
public sealed class ChangedMeanwhileException(Account now) : GraftException(Phrase.Of($"The note was changed meanwhile, to “{now.Note ?? ""}”. Nothing was saved. Save again to put yours in its place."))
{
    public Account Now => now;
}

/// Changes that leave alone what another window or command changed at the same time.
public sealed partial class AccountStore
{
    /// The person's PATH, for short commands. Null, as for anything but the real program, leaves it alone.
    public IUserPath? UserPath { get; init; }

    /// For files beside the list that belong to accounts.
    internal T Alone<T>(Func<T> change)
    {
        try
        {
            Directory.CreateDirectory(Root);
            using var gate = Gate();
            return change();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The change couldn’t be saved. {e.Message}")); }
    }

    internal bool IsListed(Account account) => account.IsDefault || Saved().Any(a => IsSame(a, account));

    // By an account as it was shown. A name can belong to another one by now.
    public Account Mark(Account shown, string? initials, string? colour, string? picture = null) => Mark(shown.Provider, shown.Name, initials, colour, picture, shown);
    public void Move(Account shown, Account beside, bool after) => Move(shown.Provider, shown.Name, beside.Name, after, shown, beside);
    public Account Rename(Account shown, string name) => Rename(shown.Provider, shown.Name, name, shown);
    public Account Remove(Account shown, bool deleteData) => Remove(shown.Provider, shown.Name, deleteData, shown);

    private static bool IsSame(Account a, Account b) => a.Provider == b.Provider && a.Created == b.Created && Files.Same(a.DataDir!, b.DataDir!);

    private static void RefuseIfAnother(Account now, Account shown)
    {
        if (!now.IsDefault && !IsSame(now, shown)) throw new GraftException(Phrase.Of($"'{shown.Name}' is another account now. Nothing was changed."));
    }

    /// The account as it is saved now, or a refusal when its name belongs to another one.
    public Account Now(Account shown)
    {
        var now = Find(shown.Provider, shown.Name);
        RefuseIfAnother(now, shown);
        return now;
    }

    /// Saves what the person made of an account as it was shown to them. What they left as it was stays as it is saved now. Null for tags leaves them all.
    public Account Describe(Account shown, IReadOnlyList<string>? tags, string? note, bool paused, string? readFrom) => Edit(shown.Provider, shown.Name, now =>
    {
        RefuseIfAnother(now, shown);
        note = Tidy(note, LongestNote);
        var isNoted = note != Tidy(shown.Note, LongestNote);
        // First, so that what it hands back is just what is saved.
        if (isNoted && now.Note != shown.Note && now.Note != note) throw new ChangedMeanwhileException(now);
        if (tags is not null) now = Tagged(now, saved => Merge(shown.Tags, tags, saved));
        if (isNoted) now = now with { Note = note };
        if (paused != shown.Paused) now = now with { Paused = paused };
        if (LimitSource.Known(readFrom) != LimitSource.Known(shown.ReadFrom)) now = now with { ReadFrom = shown.Provider == Provider.Claude ? LimitSource.Known(readFrom) : null };
        return now;
    });

    /// Hands the tags as they are saved now to the change. Throws when they can't be read.
    /// <param name="shown">The account as it was shown, when it has to be that one.</param>
    public Account ChangeTags(Provider provider, string name, Func<IReadOnlyList<string>, IReadOnlyList<string>> change, Account? shown = null) => Edit(provider, name, now =>
    {
        if (shown is not null) RefuseIfAnother(now, shown);
        return Tagged(now, change);
    });

    public Account ChangeNote(Provider provider, string name, string? note, Account? shown = null)
    {
        // Rather than cut it, as nobody would see that here.
        if (ChatNote.Tidy(note ?? "", int.MaxValue).Length > LongestNote) throw new GraftException(Phrase.Count(LongestNote, $"A note has at most 1 character. Nothing was changed.", $"A note has at most {LongestNote:count} characters. Nothing was changed."));
        return Edit(provider, name, now =>
        {
            if (shown is not null) RefuseIfAnother(now, shown);
            return now with { Note = Tidy(note, LongestNote) };
        });
    }

    public const int LongestNote = 200;

    private Account Tagged(Account now, Func<IReadOnlyList<string>, IReadOnlyList<string>> change)
    {
        var tags = change(AccountTags.Of(now, Root)).Distinct(AccountTags.Same).ToList();
        if (tags.Count > ChatNote.MostTags) throw new GraftException(Phrase.Count(ChatNote.MostTags, $"An account has at most 1 tag. Nothing was changed.", $"An account has at most {ChatNote.MostTags:count} tags. Nothing was changed."));
        var first = Tidy(tags.FirstOrDefault(), ChatNote.LongestTag);
        return now with { Group = first, MoreTags = AccountTags.Join(first, tags.Skip(1)) };
    }

    /// The person's own list, with what others added since, and without what they took away.
    private static IReadOnlyList<string> Merge(IReadOnlyList<string> shown, IReadOnlyList<string> mine, IReadOnlyList<string> saved) =>
        [.. mine.Where(t => saved.Contains(t, AccountTags.Same) || !shown.Contains(t, AccountTags.Same)), .. saved.Where(t => !shown.Contains(t, AccountTags.Same) && !mine.Contains(t, AccountTags.Same))];
}
