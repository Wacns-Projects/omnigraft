using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Backups, and starting again.</summary>
internal sealed partial class MainModel
{
    private BackupModel? backup;
    public BackupModel Backup => backup ??= Made();

    private BackupModel Made()
    {
        BackupModel its = new(backend.Backups, now,
        // Nobody knows whether the person wants any while their settings can't be read.
        () => Settings.BackUpDaily && !Settings.AreNotOwn,
        () => !Several.IsIdle ? Phrase.Of("Waits until OmniGraft is done with several accounts.") : Storage.IsBusy ? Phrase.Of("Waits until Storage is done.")
            : ClaudeInstaller.IsBusy ? Phrase.Of("Waits until Claude is updated.") : Dictation.IsDownloading ? Phrase.Of("Waits until the speech model is downloaded.") : Dictation.CanCancel ? Phrase.Of("Waits until your dictation is written.") : IsUpdating ? Phrase.Of("Waits until the update is ready.") : "", QuietAsync, LoadAsync, quitting.Token) { IsSynced = () => Sync.IsOn, WhyNoRestart = () => HoldsPages ? Phrase.Of("OmniGraft restarts for this, which would end Kimi’s web page. Stop that page first, in the menu of its account.") : "" };
        its.Gone += TakeRow;
        backend.Backups.Hides = () => (Settings.HideNames, Settings.HideEmails);
        Storage.PropertyChanged += (_, _) => its.Again();
        // Both say much more than this.
        var was = its.Waits;
        void Look(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (was != (was = its.Waits)) its.Again(); }
        Dictation.PropertyChanged += Look;
        PropertyChanged += Look;
        return its;
    }

    /// Until no usage is being read. No other check begins meanwhile, as Backup holds them back.
    private async Task QuietAsync()
    {
        if (AllRows.Any(r => r.SigningIn)) throw new GraftException(Phrase.Of("Nothing was erased, as an account is being signed in. Finish that or cancel it first."));
        while (opening > 0 || AllRows.Any(r => r.Reading)) await Task.Delay(50);
        await Usage.FinishAsync();
    }

    private int opening;
    private bool HoldsUsage => backup?.HoldsChecks == true;
    private static string UsageWaits => Phrase.Of("No usage is read while OmniGraft looks at or erases its data.");

    /// Said here, beside the account. OmniGraft itself refuses it too, for whatever else opens one.
    private void RefuseWhileErasing(Account account)
    {
        if (!account.IsDefault && backup?.HoldsChecks == true) throw new GraftException(Phrase.Of("OmniGraft looks at or erases its data now, so this account can’t be opened. Try again when that is over."));
    }

    /// Asked again, as the person can have taken a while to answer a question.
    private async Task LaunchAsync(Account account)
    {
        RefuseWhileErasing(account);
        opening++;
        try { await Task.Run(() => backend.Open(account)); }
        finally { opening--; }
    }

    /// Its folder is in the Recycle Bin.
    private void TakeRow(Account account)
    {
        // A list that is being read now may still have it.
        edits++;
        foreach (var group in Groups)
            foreach (var row in group.Rows.Where(r => !r.Account.IsDefault && LinkTo(r) == LinkTo(account)).ToList()) group.Rows.Remove(row);
        Arrange();
        ShowUsage();
    }

    public bool BacksUpDaily
    {
        get => Settings.BackUpDaily;
        set
        {
            Settings.BackUpDaily = value;
            Changed();
            SaveSettings();
            _ = Backup.DailyAsync();
        }
    }
}
