using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What reads or changes conversations in the folders of accounts for a while. Windows renames no folder in which a file is open, so erasing sends all of them away
/// first and lets none in until it is over.</summary>
internal sealed class Readers
{
    private readonly Lock gate = new();
    private CancellationTokenSource stop = new();
    private int inside;
    /// One that doesn't end by then may read in another folder. If it doesn't, the account it reads stays.
    internal TimeSpan Longest { get; init; } = TimeSpan.FromSeconds(30);

    /// Sent away, it ends as if OmniGraft quit. With isAsked the person waits for it and is told why.
    public T In<T>(CancellationToken cancel, Func<CancellationToken, T> work, bool isAsked = false)
    {
        CancellationToken away;
        lock (gate)
        {
            away = stop.Token;
            inside++;
        }
        try
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(cancel, away);
            both.Token.ThrowIfCancellationRequested();
            return work(both.Token);
        }
        catch (OperationCanceledException) when (isAsked && away.IsCancellationRequested) { throw new GraftException(Phrase.Of("OmniGraft is erasing its data, so this can’t be done now.")); }
        finally { lock (gate) inside--; }
    }

    public void SendAway()
    {
        CancellationTokenSource its;
        lock (gate) its = stop;
        its.Cancel();
        for (var until = Environment.TickCount64 + (long)Longest.TotalMilliseconds; Environment.TickCount64 < until; Thread.Sleep(20)) lock (gate) if (inside == 0) return;
    }

    public void LetBack() { lock (gate) if (stop.IsCancellationRequested) stop = new(); }
}
