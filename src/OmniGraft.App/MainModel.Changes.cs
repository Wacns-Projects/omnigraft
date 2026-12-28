using OmniGraft.Core;

namespace OmniGraft.App;

/// What a service seems to have changed about a limit. Told only if the person wants to know, and only by what is read and counted on this PC anyway.
internal sealed partial class MainModel
{
    /// Called after each reading of an account. The history can be off or a step behind, so it goes by what was read since OmniGraft started.
    private void TellOfEarlyResets(AccountRow row)
    {
        if (!row.ReadingIsCurrent || row.LastSuccess is not { } read || row.Seen.Any(r => r.At >= read)) return;
        // Four of each limit are enough: two before it, the one that shows it, and the one that says the same.
        row.Seen = [.. row.Seen.Concat(ReadingsOf(row, read)).GroupBy(r => r.Name).SelectMany(g => g.TakeLast(4))];
        var (account, listed) = (MarksOf(row).Account, row.Shares is null ? row : row.StandsAt ?? row);
        var due = new List<(Limit Limit, string Label, EarlyReset Early)>();
        foreach (var (limit, label, _) in OwnChosen(row))
            if (EarlyResets.Of([.. row.Seen.Where(r => r.Name == limit.Name)], row.Account.Provider) is [.., var early] && LowUsage.ResetEarly(Settings, account, limit.Name, early, now())) due.Add((limit, label, early));
        if (due.Count == 0) return;
        // A service that gives one back mostly gives all of them back.
        var (first, app) = (due.MaxBy(d => d.Early.Due), Providers.Label(row.Account.Provider));
        var left = string.Join(" ", due.Select(d => LeftOf(d.Limit, d.Label)));
        var notice = new HeldNotice(now(), Phrase.Of($"{app} limit reset early"), $"{listed.RealName}: {left}{(first.Early.MayBeSaved ? " " + Phrase.Of("Using a saved reset would look the same.") : "")}{(first.Early.MayBePlan ? " " + Phrase.Of("A new plan would look the same.") : "")}",
            due.Count == 1 ? [new(HeldKind.WasDue, first.Early.Due)] : [], App: row.Account.Provider, Name: listed.RealName, Key: Key(listed.Account));
        TellAll(listed, [(notice, EventOf(row, listed, first.Limit, LimitEvent.EarlyReset))], [.. due.Where(d => d.Limit != first.Limit).Select(d => EventOf(row, listed, d.Limit, LimitEvent.EarlyReset))], marked: true);
    }

    private static readonly TimeSpan ComparesEvery = TimeSpan.FromHours(6);
    private bool comparing;
    private DateTimeOffset? lastCompared;

    /// Says when one percent of a limit seems to buy less or more than before. Called every minute. Reads only files on this PC, never a limit.
    public async Task WatchWorthAsync()
    {
        if (comparing || !Settings.AlertWhenWorthChanges || !Settings.KeepHistory || !ShowsList || lastCompared is { } last && (now() - last).Duration() < ComparesEvery) return;
        (comparing, lastCompared) = (true, now());
        var tokens = new TokensModel(backend, () => Counted, now, quitting.Token) { Story = StoryAsync };
        try
        {
            await tokens.CountAsync();
            foreach (var row in AllRows.Where(r => !r.Account.Paused && r.LastSuccess is not null).ToList())
            {
                try
                {
                    foreach (var (limit, label, _) in OwnChosen(row).ToList())
                    {
                        var change = await tokens.ChangeOfAsync(row.Account, label);
                        // Turned off, or removed from the list, while the chats were counted.
                        if (quitting.IsCancellationRequested || !AllRows.Contains(row) || change is null || !LowUsage.WorthChanged(Settings, MarksOf(row).Account, limit.Name, change)) continue;
                        var listed = row.Shares is null ? row : row.StandsAt ?? row;
                        var notice = new HeldNotice(now(), change.Times < 1 ? Phrase.Of($"A {Providers.Label(row.Account.Provider)} limit seems to buy less") : Phrase.Of($"A {Providers.Label(row.Account.Provider)} limit seems to buy more"),
                            $"{listed.RealName}: {Phrase.Of($"One percent of the {Inside(label)} limit seems to buy {LimitLook.Than(change.Times)}, since about {Wording.At(change.Since, now())}.")} {(change.IsSamePlan ? Phrase.Of("Steady use elsewhere would look the same.") : Phrase.Of("A new plan or steady use elsewhere would look the same."))}",
                            About: Place.Usage, App: row.Account.Provider, Name: listed.RealName, Key: Key(listed.Account));
                        TellAll(listed, [(notice, EventOf(row, listed, limit, LimitEvent.WorthChange))], [], marked: true);
                    }
                }
                // Its history can't be read. The others can be compared all the same.
                catch (Exception e) when (TokenCounting.IsUnreadable(e)) { }
            }
        }
        // Usage and cost says what is wrong with a file, and a later look tries again.
        catch (Exception e) when (e is OperationCanceledException || TokenCounting.IsUnreadable(e)) { }
        finally { tokens.Close(); comparing = false; }
    }
}
