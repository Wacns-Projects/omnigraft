using OmniGraft.Core;

namespace OmniGraft.App;

/// Accounts that show the same conversations.
internal sealed partial class MainModel
{
    public IReadOnlyList<Account> SharesWith(AccountRow row) => backend.SharesWith(row.Account);
    public IReadOnlyList<AccountRow> CanShareWith(AccountRow row) => [.. AllRows.Where(r => r != row && r.Provider == row.Provider && ChatShares.CanShare(r.Account))];

    public Task<string> ShareAsync(AccountRow row, IReadOnlyList<AccountRow> with, CancellationToken cancel) => SharedAsync(() => backend.Share([row.Account, .. with.Select(r => r.Account)], cancel).ToString());
    public Task<string> BringSharedAsync(AccountRow row, CancellationToken cancel) => SharedAsync(() => backend.BringShared(row.Account, cancel).ToString());
    public Task<string> StopSharingAsync(AccountRow row, bool keep, CancellationToken cancel) => SharedAsync(() =>
        backend.StopSharing(row.Account, keep, cancel) is > 0 and var count ? Phrase.Count(count, $"It shares no more. 1 conversation moved to Deleted.", $"It shares no more. {Numbers.Count(count):count} conversations moved to Deleted.") : Phrase.Of("It shares no more."));

    private static async Task<string> SharedAsync(Func<string> act)
    {
        try { return await Task.Run(act); }
        catch (OperationCanceledException) { return Phrase.Of("Stopped. What was copied stays, and the rest follows the next time."); }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The conversations couldn’t be brought in step.")); }
    }

    private HashSet<Account> lastOpen = [];

    /// Once its app is closed, the others get what was said there. Nobody waits for it, and what doesn't work is tried again before one of them opens.
    private void BringClosed()
    {
        var open = AllRows.Where(r => r.IsOpen == true && !r.IsInTerminal).Select(r => r.Account).ToHashSet();
        var closed = lastOpen.Where(a => !open.Contains(a) && ChatShares.CanShare(a)).ToList();
        lastOpen = open;
        if (closed.Count > 0) _ = Task.Run(() => { foreach (var account in closed) try { backend.BringShared(account, quitting.Token); } catch (Exception e) when (e is not OutOfMemoryException) { } });
    }
}
