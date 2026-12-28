namespace OmniGraft.Core;

/// <summary>A reply at one entry and whose it is. IsBeside says that the entry isn't one that surely uses the limit that is looked at.</summary>
internal sealed record LimitUse(Account Account, TokenUse Use, Whose Whose, bool IsBeside)
{
    /// Every reply once, though copying a chat to another account leaves it in the folders of both. It was made only at one of them, and nothing says at which. So it stays with the
    /// first, and where the entries disagree on whose it is, that isn't known. An added folder is mostly an old copy, and what an account says of the same reply goes before it.
    public static List<LimitUse> Once(IEnumerable<LimitUse> all)
    {
        var (kept, places) = (new List<LimitUse>(), new Dictionary<ulong, int>());
        foreach (var its in all)
        {
            if (its.Use.Id == 0 || places.TryAdd(its.Use.Id, kept.Count)) { kept.Add(its); continue; }
            var at = places[its.Use.Id];
            var first = kept[at];
            // The fuller count, as within one entry.
            var use = its.Use.Total > first.Use.Total ? its.Use with { Session = first.Use.Session, Project = first.Use.Project } : first.Use;
            kept[at] = first with
            {
                Use = use, IsBeside = first.IsBeside && its.IsBeside,
                Whose = its.Whose == first.Whose || its.Account.IsPlace && !first.Account.IsPlace ? first.Whose : Whose.Unknown,
            };
        }
        return kept;
    }
}
