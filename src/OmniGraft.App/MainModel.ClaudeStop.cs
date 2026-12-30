using OmniGraft.Core;

namespace OmniGraft.App;

/// Whether Claude may update itself.
internal sealed partial class MainModel
{
    public Task<ClaudeStopState?> ClaudeStopAsync() => Task.Run(backend.ClaudeStop);

    /// False when the person said no to Windows. The list says it too, so it looks again.
    public async Task<bool> SetClaudeStopAsync(bool stops)
    {
        try { return await Task.Run(() => stops ? backend.StopClaudeUpdatesAsync() : backend.LetClaudeUpdateAsync()); }
        finally { await PollAsync(); }
    }

    /// Only counts while Claude is told not to update itself. Otherwise it wouldn't wait for anybody.
    public bool UpdateClaudeQuietly { get => Settings.UpdateClaudeQuietly; set { (Settings.ClaudeTried, Settings.ClaudeWaitsSince) = ("", null); Choose(() => Settings.UpdateClaudeQuietly = value); } }
    public Task<bool> CanUpdateClaudeQuietlyAsync() => Task.Run(() => backend.CanUpdateClaudeQuietly);

    /// Nothing that OmniGraft does itself with the accounts would come in between.
    internal bool LeavesClaudeAlone => ShowsList && Several.IsIdle && !Several.IsQuitting && backup?.IsAtWork != true && opening == 0 && !AllRows.Any(r => r.Busy || r.SigningIn)
        && ClaudeUpdates.IsIdle && ClaudeUpdates.Settled.IsCompleted;

    /// Notes which version is tried by itself, "" for none. False when that couldn't be saved, as it would be tried for ever then.
    internal bool TriesClaude(string version)
    {
        Settings.ClaudeTried = version;
        if (TrySave()) return true;
        Settings.ClaudeTried = "";
        return false;
    }

    internal void ClaudeIsNew() { if (Settings.ClaudeWaitsSince is null) return; Settings.ClaudeWaitsSince = null; SaveSettings(); }

    /// Security fixes must not wait for ever without a word.
    internal void ClaudeWaits(string version, TimeSpan tellsAfter)
    {
        if (Settings.ClaudeWaitsSince is not { } since || since > now()) { Settings.ClaudeWaitsSince = now(); SaveSettings(); return; }
        if (now() - since < tellsAfter) return;
        Settings.ClaudeWaitsSince = now();
        SaveSettings();
        TellOfClaude(Phrase.Of($"Claude {version} is still waiting"), Phrase.Of("OmniGraft has found no quiet moment for a week. To install it now, choose “Look for a newer version” under Claude on the Accounts page."));
    }

    /// It is saved with the past notifications, so it names no account.
    internal void TellOfClaude(bool isInstalled, string version, int left) => TellOfClaude(
        isInstalled ? Phrase.Of("Claude was updated") : left > 0 ? Phrase.Of("Not all accounts of Claude are open again") : Phrase.Of($"Claude {version} couldn’t be installed by itself"),
        string.Join(" ", new[]
        {
            isInstalled ? Phrase.Of($"Claude {version} was installed while nothing was at work.") : left > 0 ? "" : Phrase.Of("It isn’t tried again without you. Choose “Look for a newer version” under Claude on the Accounts page."),
            left > 0 ? Phrase.Count(left, $"1 account that was open is still closed.", $"{Numbers.Count(left):count} accounts that were open are still closed.") : isInstalled ? Phrase.Of("What was open is open again.") : "",
        }.Where(t => t.Length > 0)));

    private void TellOfClaude(string title, string text)
    {
        if (!Mutes(Provider.Claude)) { Tell(NoticeKind.ClaudeUpdate, title, text, keep: true); return; }
        Remember(new PastNotice(Guid.NewGuid(), now(), NoticeKind.ClaudeUpdate, title, text) { Held = HeldBy.Muted, App = Providers.Key(Provider.Claude) });
    }
}
