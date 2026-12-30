using OmniGraft.Core;

namespace OmniGraft.App;

/// An update of ChatGPT or Antigravity begins with a click inside the app, which nobody here can stop or see coming. That one waits can be seen, and so can work in another account.
internal sealed partial class MainModel
{
    private readonly HashSet<(Provider App, Version Version)> cautioned = [];
    private bool looksForWaiting;

    /// Raised once for each version, when there is something to be careful about.
    public event Action<AppGroup>? Cautioned;

    /// Called every minute. Nothing is read about sessions unless an update waits and could close more than the account it is clicked in.
    public async Task LookForWaitingAsync()
    {
        if (looksForWaiting) return;
        looksForWaiting = true;
        try
        {
            foreach (var group in Groups.Where(g => g.Provider is Provider.ChatGpt or Provider.Antigravity).ToList())
            {
                var open = ShowsList && ShowConversations ? group.Rows.Where(r => r.IsOpen == true).ToList() : [];
                var accounts = open.Select(r => r.Account).ToList();
                Version? waiting = null;
                IReadOnlyList<Account> busy = [];
                if (open.Count > 1) (waiting, busy) = await Task.Run(() => backend.WaitingVersion(group.Provider) is { } next ? (next, accounts.Where(a => backend.HasWork(a, quitting.Token)).ToList()) : ((Version?)null, []), quitting.Token);
                group.Endangered = [.. open.Where(r => r.IsOpen == true && busy.Contains(r.Account))];
                if (group.Caution.Length == 0 || waiting is null || cautioned.Contains((group.Provider, waiting))) continue;
                var muted = Mutes(group.Provider);
                // Hours later it wouldn't be true any more, so in the quiet hours it isn't kept but told by a later look.
                if (!muted && HoldsBack(group.CautionTitle, group.Caution, keep: false, Place.Accounts, group.Provider)) continue;
                cautioned.Add((group.Provider, waiting));
                // Without the names of accounts, as it is saved.
                Remember(new PastNotice(Guid.NewGuid(), now(), NoticeKind.ClaudeUpdate, group.CautionTitle, Phrase.Of("It closes every open account of the app, and one was still at work.")) { Held = muted ? HeldBy.Muted : null, App = Providers.Key(group.Provider) });
                if (!muted) Cautioned?.Invoke(group);
            }
        }
        // The next look is a minute away, and what was said last may not be true any more.
        catch (Exception e) when (e is not OutOfMemoryException) { foreach (var group in Groups) group.Endangered = []; }
        finally { looksForWaiting = false; }
    }
}
