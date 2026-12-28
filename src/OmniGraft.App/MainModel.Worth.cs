using OmniGraft.Core;

namespace OmniGraft.App;

internal sealed partial class MainModel
{
    /// The marks that a reading of whoever is signed in has. One that wasn't read itself, as another entry shares its allowance, has them from its sign-in.
    private static LimitEntry EntryOf(AccountRow row, IReadOnlyList<LimitReading> history) =>
        new(row.Account, row.Source, row.LastSuccess is null ? Figures.Mark(row.Account, row.SignIn?.Allowance) : row.WhosePast, PersonOf(row), row.SignIn?.Claude, history);

    /// Limits that are taken off a row, because they have reset since they were read, still have a past.
    private static void KeepOver(AccountRow row, List<Limit> holding)
    {
        if (row.LastSuccess is not { } read) return;
        var over = row.RawLimits.Except(holding);
        row.Over = ([.. row.Over is { } known && known.Read == read ? known.Limits.Concat(over) : over], read);
    }

    /// The limit an account shows by this name, or one that has reset and was taken off since, with all that were read together with it.
    private (Limit Limit, DateTimeOffset Read, IReadOnlyList<Limit> All)? LimitOf(AccountRow row, string label)
    {
        if (row.ReadAt is { } read && row.Chosen.FirstOrDefault(l => l.Label == label).Limit is { } limit) return (limit, read, row.Newest.RawLimits);
        List<AccountRow> all = [row, .. row.Joined.Where(r => r != row)];
        // After a newer reading that has no such limit, the account has none.
        if (all.Where(r => r.Over is not null).MaxBy(r => r.Over!.Value.Read) is not { Over: { } over } its || all.Any(r => r.LastSuccess > over.Read)) return null;
        return Listing.Choose(over.Limits, row.Provider, Settings).FirstOrDefault(l => l.Label == label).Limit is { } ended ? (ended, over.Read, [.. its.RawLimits, .. over.Limits]) : null;
    }

    /// What was read already about one limit of an account, of every entry that certainly uses it and of the others of the app, without the counts. Null when the account no longer shows a limit of that name.
    private async Task<LimitCase?> StoryAsync(Account account, string label)
    {
        await saves.Done;
        if (AllRows.FirstOrDefault(r => Key(r.Account) == Key(account)) is not { } row || LimitOf(row, label) is not var (limit, read, limits)) return null;
        IReadOnlyList<AccountRow> with = row.Joined.Count > 0 ? row.Joined : [row];
        var isClaude = account.Provider == Provider.Claude;
        // Also those that are paused, as they can still be used.
        List<Account> all = [.. Counted.Where(a => a.Provider == account.Provider)];
        List<Account> others = [.. all.Where(a => with.All(r => Key(r.Account) != Key(a)))];
        // One that can't be read says nothing about who was signed in there.
        LimitEntry Beside(Account other)
        {
            try { return new(other, null, null, null, null, isClaude ? [] : backend.LoadHistory(other)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { return new(other, null, null, null, null, []) { IsUnread = true }; }
        }
        // Claude's chats are looked up in its lists.
        var (entries, beside, owners) = await Task.Run(() => (with.Select(r => (Row: r, History: backend.LoadHistory(r.Account))).ToList(),
            others.Select(Beside).ToList(), isClaude ? backend.OwnersOf(all) : ChatOwners.None));
        // The marks last, as somebody else can have signed in meanwhile.
        return new(row.Account, limit, read, limits, [.. entries.Select(e => EntryOf(e.Row, e.History))],
            isClaude ? beside : [.. beside.Select(e => e.NextTo(row.SignIn?.Allowance ?? row.Allowance, row.SignIn?.Email, AllRows.FirstOrDefault(r => Key(r.Account) == Key(e.Account))?.SignIn))], Settings.KeepHistory) { Owners = owners };
    }
}
