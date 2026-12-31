using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Remembers which accounts are open, for the next time that Windows starts OmniGraft. Used from the UI thread only.</summary>
internal sealed class Reopening(IBackend backend, Func<DateTimeOffset> now, Func<bool> wanted, Func<bool> isHeldBack)
{
    /// Windows closes the apps one after another, and OmniGraft can see some of them go before its own turn comes.
    internal static readonly TimeSpan ClosedByWindows = TimeSpan.FromSeconds(15);

    private IReadOnlyList<AccountLink> open = [];
    private IReadOnlyList<AccountLink>? saved;
    private readonly Dictionary<AccountLink, DateTimeOffset> closed = [];
    private bool ended;

    /// Those to open again. They stay noted until that is done, as the PC can restart once more meanwhile.
    public IReadOnlyList<AccountLink> Waiting { get; private set; } = [];

    /// Before the first look at what is open now, which takes the place of what was.
    public void Begin(bool byWindows) { if (byWindows && wanted()) Waiting = backend.LoadLastOpen(); }

    public void See(IReadOnlyList<AccountLink> found)
    {
        if (ended) return;
        foreach (var gone in open.Except(found)) closed[gone] = now();
        foreach (var its in found) closed.Remove(its);
        open = found;
        Save(wanted() ? [.. found.Union(Waiting)] : []);
    }

    public void Done() { Waiting = []; See(open); }

    /// Windows restarts, shuts down or signs out. From here on, accounts only close.
    public void WindowsEnds()
    {
        if (ended) return;
        ended = true;
        if (wanted()) Save([.. open.Union(Waiting).Union(closed.Where(c => now() - c.Value <= ClosedByWindows).Select(c => c.Key))]);
    }

    /// Without OmniGraft, nobody knows which accounts are open later.
    public void Quits()
    {
        if (ended) return;
        ended = true;
        Save([]);
    }

    private void Save(IReadOnlyList<AccountLink> all)
    {
        if (isHeldBack() || saved is not null && saved.ToHashSet().SetEquals(all)) return;
        try { backend.SaveLastOpen(all); saved = all; }
        // The next look tries again.
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }
}

/// How the accounts come back that were open before Windows restarted.
internal sealed partial class MainModel
{
    public Reopening Reopening => field ??= new(backend, now, () => Settings.ReopenAfterRestart, () => backup?.HoldsChecks == true);
    public bool ReopenAfterRestart { get => Settings.ReopenAfterRestart; set { Choose(() => Settings.ReopenAfterRestart = value); NoteOpen(); } }

    /// Those in a terminal have no window that could be found again.
    private void NoteOpen() => Reopening.See([.. AllRows.Where(r => r.IsOpen == true && !r.IsInTerminal).Select(LinkTo)]);

    /// After the first look at what is open. Nobody may be there, so nothing is asked, and what stays closed is told.
    public async Task ReopenAsync()
    {
        if (Reopening.Waiting is not { Count: > 0 } before) return;
        var rows = AllRows.Where(r => !r.IsInTerminal && before.Contains(LinkTo(r))).ToList();
        IReadOnlyList<Account> together = [.. rows.Select(r => r.Account)];
        var failed = new List<Func<string>>();
        foreach (var row in rows.Where(r => r.IsOpen != true))
        {
            if (quitting.IsCancellationRequested || !Settings.ReopenAfterRestart) return;
            if (await OpenOneAsync(row, together, asks: false) is { } why)
                failed.Add(() => $"{Phrase.Of($"{row.FullName} was open before Windows restarted.")} {why(alone: true)}");
        }
        await PollAsync();
        Reopening.Done();
        if (failed.Count > 0) Say(() => string.Join(" ", failed.Select(f => f())), true);
    }
}
