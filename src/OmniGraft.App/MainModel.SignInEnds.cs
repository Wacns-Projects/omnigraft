using OmniGraft.Core;

namespace OmniGraft.App;

/// When the sign-in of a command runs out for good, which only Claude Code says. It renews one that is used, and then the date moves on.
internal sealed partial class MainModel
{
    public bool AlertBeforeSignInEnds { get => Settings.AlertBeforeSignInEnds; set => Choose(() => Settings.AlertBeforeSignInEnds = value); }

    private void TellSignInEnds(AccountRow row)
    {
        var account = row.Account;
        if (account.Paused || row.SignIn?.Ends is not { } end || !LowUsage.SignInEnds(Settings, Key(account), end, now())) return;
        SaveSettings();
        var notice = new HeldNotice(now(), Phrase.Of($"A sign-in to {Apps.ProgramName(account.Provider)} ends soon"), row.RealName + ":", [new(HeldKind.SignInEnds, end)], App: account.Provider, Name: row.RealName, Key: Key(account));
        var muted = Mutes(account.Provider);
        var held = !muted && Quiet.Hold(notice.Title, notice.Text, keep: true, notice.Times, notice.About, app: notice.App, name: notice.Name, key: notice.Key);
        if (held) { SaveSettings(); Changed(nameof(QuietState)); }
        Remember(new PastNotice(Guid.NewGuid(), notice.At, NoticeKind.Limit, notice.Title, "")
        {
            Held = muted ? HeldBy.Muted : held ? HeldBy.QuietHours : null, App = Providers.Key(account.Provider), Account = PastNotices.MarkOf(account), Times = [new(nameof(HeldKind.SignInEnds), end)],
        });
        if (!muted && !held) Raise(notice.Title, () => notice.Worded(notice.At), notice.About, Undetailed.Account);
    }

    /// Stands in the details of the account while that is near or over.
    private string SignInEndText(AccountRow row) => row.SignIn is not { OutOfCommand: false, Ends: { } end } || end - now() > LowUsage.BeforeSignInEnds ? ""
        : end <= now() ? Phrase.Of($"The sign-in to {Apps.ProgramName(row.Account.Provider)} has ended. Sign in again to use it.")
        : Phrase.Of($"The sign-in to {Apps.ProgramName(row.Account.Provider)} ends {Wording.When(end, now())}. Using it doesn’t extend it, so sign in again before.");
}
