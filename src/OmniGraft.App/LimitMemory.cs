using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The figures that were read last and those of before, kept on the disk for the next start. Used from the UI thread only.</summary>
internal sealed class LimitMemory(IBackend backend, SaveQueue saves, Func<DateTimeOffset> now)
{
    private IReadOnlyDictionary<string, Figures>? before;
    private DateTimeOffset? trimmed;

    /// What was known when OmniGraft last ran.
    public Figures? Of(Account account) =>
        (before ??= backend.LoadFigures()).GetValueOrDefault(Figures.KeyOf(account)) is { } known && known.Created == account.Created ? known : null;

    public void Keep(IReadOnlyDictionary<string, Figures> all) => saves.Add(() => backend.SaveFigures(all));

    public void Add(Account account, IReadOnlyList<LimitReading> readings) => saves.Add(() => backend.AddHistory(account, readings));

    /// Once a day, for every account, also those that are no longer read.
    public void Trim()
    {
        var at = now();
        if (trimmed is { } last && (at - last).Duration() < TimeSpan.FromDays(1)) return;
        trimmed = at;
        saves.Add(() => backend.TrimHistory(at));
        saves.Add(() => backend.AddNotices([], at));
    }

    /// Readings of which nobody knows whose they are: all of an account, or those from one source.
    public void ForgetUnknown(Account account, string? source) => saves.Add(() => backend.ClearUnknownHistory(account, now(), source));

    /// In turn, or a reading that is still being saved would bring the file back.
    public Task ClearAsync(Account account) => saves.InTurn(() => { backend.ClearHistory(account); return true; });
}
