namespace OmniGraft.Core;

/// <summary>What a view of the limits shows of one account. Problem says why there is nothing newer.</summary>
public sealed record WatchedLimits(Account Account, LastReading? Reading, string? Problem);

/// <summary>Keeps a view of the limits up to date. What the app or another command has read is used first, and a service is asked only when that has become too old.</summary>
/// <param name="every">How old the figures get before an account is asked again.</param>
public sealed class LimitWatch(TimeSpan every, Func<Account, Task<UsageReport>> read, Func<Account, LastReading?> last, Func<DateTimeOffset> now)
{
    /// IsKept says that others can use the reading too, as long as the same person is signed in.
    private sealed record Answer(LastReading? Reading, string? Problem, DateTimeOffset Next, bool IsKept = false);
    private readonly Dictionary<(Provider, string?), Answer> asked = [];
    private readonly Dictionary<(Provider, string?), bool> anyway = [];

    /// Meant to be called about once a minute.
    public async Task<IReadOnlyList<WatchedLimits>> LookAsync(IReadOnlyList<Account> accounts)
    {
        // Who names an account whose checks are off wants it read anyway. Turned off while the view is open, it may be because the login is on another PC now.
        accounts = accounts.Select(a => a with { Paused = anyway[Key(a)] = a.Paused && anyway.GetValueOrDefault(Key(a), true) }).ToList();
        var due = accounts.Where(a => last(a) is var its && !IsFresh(its) && (!(asked.GetValueOrDefault(Key(a)) is { } answer && answer.Next > now())
            // The sign-in has changed since, so the figures of then can't be shown any more.
            || its is null && answer.IsKept)).ToList();
        foreach (var (account, answer) in await Usage.OnceEachAsync(due, AskAsync)) asked[Key(account)] = answer;
        return accounts.Select(a =>
        {
            var answer = asked.GetValueOrDefault(Key(a));
            // The answer of just now is newer than anything another program could have left.
            var reading = due.Contains(a) && answer?.Reading is { } its ? its : last(a) ?? (answer is { IsKept: false } ? answer.Reading : null);
            return new WatchedLimits(a, reading is null ? null : reading with { Limits = reading.Limits.Where(l => Figures.StillHolds(l, reading.Read, now())).ToList() },
                IsFresh(reading) ? null : answer?.Problem);
        }).ToList();
    }

    private static (Provider, string?) Key(Account account) => (account.Provider, account.DataDir);
    private bool IsFresh(LastReading? reading) => reading is not null && now() - reading.Read < every;

    private async Task<Answer> AskAsync(Account account)
    {
        try { return new(LastReading.From(await read(account), now()), null, now() + every, last(account) is not null); }
        catch (TooSoonException e) when (e.ServiceAsked) { return new(null, e.Message, e.Until); }
        // Somebody else asked first, or an agent is at work there. The next look tries again.
        catch (TooSoonException) { return new(null, last(account) is null ? "Something else asked for it less than a minute ago. The next look is in a minute." : null, now()); }
        catch (AtWorkException e) { return new(null, e.Message, now()); }
        catch (BusyException e) { return new(null, e.Message, now() + (e.Wait ?? every)); }
        catch (GraftException e) { return new(null, e.Message, now() + every); }
        catch (OperationCanceledException) { return new(null, "The service took too long to answer.", now() + every); }
        catch (Exception e) { return new(null, $"Its usage couldn't be read ({e.GetType().Name}).", now() + every); }
    }
}
