namespace OmniGraft.Core;

/// <summary>What a view of the limits shows of one account. Problem says why there is nothing newer.</summary>
public sealed record WatchedLimits(Account Account, LastReading? Reading, string? Problem)
{
    /// LastReading.Of has this reading too, and hands it back only while the same person is signed in.
    public bool IsKept { get; init; }
}

/// <summary>Keeps a view of the limits up to date. What the app or another command has read is used first, and a service is asked only when that has become too old.</summary>
/// <param name="every">How old the figures get before an account is asked again.</param>
/// <param name="allows">Whether an account may be used on the network of now.</param>
public sealed class LimitWatch(TimeSpan every, Func<Account, Task<UsageReport>> read, Func<Account, LastReading?> last, Func<DateTimeOffset> now, Func<Account, bool>? allows = null)
{
    /// IsKept says that others can use the reading too, as long as the same person is signed in.
    private sealed record Answer(LastReading? Reading, string? Problem, DateTimeOffset Next, bool IsKept = false)
    {
        public DateTimeOffset At { get; init; }
        /// The service wants to be left alone until Next, also when a person asks.
        public bool Waits { get; init; }
    }
    private static readonly TimeSpan AtLeast = TimeSpan.FromMinutes(1);
    private readonly Dictionary<(Provider, string?), Answer> asked = [];
    private readonly Dictionary<(Provider, string?), bool> anyway = [];

    /// Meant to be called about once a minute.
    /// <param name="byHand">The person asked for new figures, so only those of the last minute are new enough. ReadGate still has the last word.</param>
    public async Task<IReadOnlyList<WatchedLimits>> LookAsync(IReadOnlyList<Account> accounts, bool byHand = false)
    {
        bool IsFresh(LastReading? reading) => reading is not null && now() - reading.Read < (byHand && every > AtLeast ? AtLeast : every);
        bool IsAnswered(Answer? answer) => answer is not null && answer.Next > now() && (!byHand || answer.Waits || now() - answer.At < AtLeast);
        // Who names an account whose checks are off wants it read anyway. Turned off while the view is open, it may be because the login is on another PC now.
        accounts = accounts.Select(a => a with { Paused = anyway[Key(a)] = a.Paused && anyway.GetValueOrDefault(Key(a), true) }).ToList();
        var due = accounts.Where(a => last(a) is var its && !IsFresh(its) && (!(asked.GetValueOrDefault(Key(a)) is var answer && IsAnswered(answer))
            // The sign-in has changed since, so the figures of then can't be shown any more.
            || its is null && answer is { IsKept: true })).ToList();
        foreach (var (account, answer) in await Usage.OnceEachAsync(due, AskAsync, allows)) asked[Key(account)] = answer with { At = now() };
        return accounts.Select(a =>
        {
            var answer = asked.GetValueOrDefault(Key(a));
            // The answer of just now is newer than anything another program could have left.
            var reading = due.Contains(a) && answer?.Reading is { } its ? its : last(a) ?? (answer is { IsKept: false } ? answer.Reading : null);
            return new WatchedLimits(a, reading is null ? null : reading with { Limits = reading.Limits.Where(l => Figures.StillHolds(l, reading.Read, now())).ToList() },
                IsFresh(reading) ? null : answer?.Problem) { IsKept = last(a) is not null };
        }).ToList();
    }

    private static (Provider, string?) Key(Account account) => (account.Provider, account.DataDir);

    private async Task<Answer> AskAsync(Account account)
    {
        try { return new(LastReading.From(await read(account), now()), null, now() + every, last(account) is not null); }
        catch (TooSoonException e) when (e.ServiceAsked) { return new(null, e.Message, e.Until) { Waits = true }; }
        // Somebody else asked first, or an agent is at work there. The next look tries again.
        catch (TooSoonException) { return new(null, last(account) is null ? "Something else asked for it less than a minute ago. The next look is in a minute." : null, now()); }
        // That was a look, and the next one within a minute would only be refused.
        catch (NotNotedException e) { return new(null, e.Message, now() + AtLeast); }
        catch (AtWorkException e) { return new(null, e.Message, now()); }
        catch (BusyException e) { return new(null, e.Message, now() + (e.Wait ?? every)) { Waits = true }; }
        catch (GraftException e) { return new(null, e.Message, now() + every); }
        catch (OperationCanceledException) { return new(null, "The service took too long to answer.", now() + every); }
        catch (Exception e) { return new(null, $"Its usage couldn't be read ({e.GetType().Name}).", now() + every); }
    }
}
