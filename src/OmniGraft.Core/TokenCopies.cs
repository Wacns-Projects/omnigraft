namespace OmniGraft.Core;

/// <summary>For sums over several accounts and added folders. A conversation that was copied to another account has the same replies in both, and each was made and paid for only once.</summary>
public static class TokenCopies
{
    /// Every reply once: at the first one that has it, with the fuller count. One without a mark is never taken for a copy.
    public static List<(T From, TokenUse Use)> Once<T>(IEnumerable<(T From, TokenUse Use)> all)
    {
        var (kept, places) = (new List<(T From, TokenUse Use)>(), new Dictionary<ulong, int>());
        foreach (var its in all)
        {
            if (its.Use.Id == 0 || places.TryAdd(its.Use.Id, kept.Count)) { kept.Add(its); continue; }
            var (from, first) = kept[places[its.Use.Id]];
            if (its.Use.Total > first.Total) kept[places[its.Use.Id]] = (from, its.Use with { At = first.At, Project = first.Project, Session = first.Session });
        }
        return kept;
    }

    public static IEnumerable<TokenUse> Once(IEnumerable<IReadOnlyList<TokenUse>> accounts) => Once(accounts.SelectMany(a => a.Select(u => (0, u)))).Select(u => u.Use);
}
