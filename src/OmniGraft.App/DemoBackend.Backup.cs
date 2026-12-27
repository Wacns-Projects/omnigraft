using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    public IBackups Backups => demoBackups ??= new(this);
    private DemoBackups? demoBackups;

    /// For pictures.
    public UndoOffer? BackupOffer { get; init; }
    public bool EraseIsBlocked { get; init; }

    /// Nothing is saved or restored: it only shows what it looks like.
    internal sealed class DemoBackups(DemoBackend demo) : IBackups
    {
        private const string Refused = "The demo changes nothing.";
        private static DateTimeOffset Day(int ago) => DateTimeOffset.Now.Date.AddDays(-ago).AddHours(9).AddMinutes(12);

        public IReadOnlyList<MadeBackup> Made() => [.. new[] { 0, 1, 3, 4, 8 }.Select(d => new MadeBackup($"{d}", Day(d)))];
        public UndoOffer? Undo() => demo.BackupOffer;
        public Damage? Found() => null;
        public void Save(string file) => throw new GraftException(Refused);
        public void SaveDaily() { }
        public void Prepare(NextKind kind, Backup? backup, bool settings, bool accounts) => throw new GraftException(Refused);
        public void EraseAccounts(EraseLook look, Action<int> begins, CancellationToken stop) => throw new GraftException(Refused);
        public IReadOnlyList<SettingChange> LookAtReset() => SettingsBackup.Changes(new() { Theme = Theme.Dark, Rings = true, RefreshEvery = 5, RedBelow = 20, QuietAtNight = true, UsageKey = "Ctrl+Shift+U" }, new());

        public RestoreOffer LookAtUndo() => new(new(Day(0), [], null), SettingsBackup.Changes(new() { Theme = Theme.Dark, Rings = true, AlertBelow = 20 }, new() { AlertBelow = 5 }), demo.BackupOffer?.Kind == NextKind.Reset ? null
            : new([new(Provider.Claude, "work", RestoreKind.Changed, ["tags", "note"]), new(Provider.ChatGpt, "team", RestoreKind.Leaves, [])], 3, []) { ChangesOrder = true });

        public RestoreOffer Read(string file) => new(new(Day(int.TryParse(file, out var ago) ? ago : 3), [], []), SettingsBackup.Changes(new() { AlertBelow = 5 }, new() { Theme = Theme.Dark, Rings = true, AlertBelow = 20, QuietAtNight = true, AppOrder = [Provider.ChatGpt, Provider.Claude, Provider.Antigravity] }), new(
        [
            new(Provider.Claude, Account.DefaultName, RestoreKind.Same, []) { IsDefault = true }, new(Provider.Claude, "work", RestoreKind.Changed, ["tags", "note"]), new(Provider.Claude, "studio", RestoreKind.Same, []),
            new(Provider.Claude, "old-client", RestoreKind.Back, []) { ComesPaused = true }, new(Provider.ChatGpt, "team", RestoreKind.New, []), new(Provider.ChatGpt, "archive", RestoreKind.LeftOut, []),
        ], 1, []) { ChangesOrder = true });

        public EraseLook LookAtErase()
        {
            var accounts = demo.Accounts().Where(a => !a.IsDefault).ToList();
            return new(accounts, 2, 214, demo.EraseIsBlocked ? [new(accounts[0], "It is open. Quit it first.")] : []) { OnlyListed = [.. accounts.Where(a => a.LimitsOnly)], Stays = 2, Bytes = 6_800_000_000, Others = [new(null, ["my-app", "notes.txt"], 48, 12_400_000)] };
        }
    }
}
