namespace OmniGraft.Core;

/// <summary>Claude apps of two accounts can list the same conversations of Claude Code. Two that write to one conversation at once lose parts of it.</summary>
public static class SameChats
{
    /// What to ask before the app of this account opens beside another one, or null. Asked each time, as it matters each time.
    /// Together are accounts that were open with it just before, which aren't asked about.
    public static string? Question(Account account, IReadOnlyList<Account> accounts, IReadOnlyList<Account>? together = null) => Question(account, accounts, a =>
    {
        // Windows doesn't always say. Asking once too often does no harm.
        try { return Running.Find(a) is not null; }
        catch (GraftException) { return a != account; }
    }, together);

    internal static string? Question(Account account, IReadOnlyList<Account> accounts, Func<Account, bool> isOpen, IReadOnlyList<Account>? together = null)
    {
        if (!IsApp(account)) return null;
        // The lists are read first, because most accounts share nothing, and asking Windows takes longer.
        var own = Listed(account);
        if (own.Count == 0) return null;
        var same = accounts.Where(a => a != account && IsApp(a) && together?.Any(t => ClaudeUpdate.IsSame(t, a)) != true)
            .Select(a => (Account: a, Count: Listed(a).Count(own.Contains))).Where(a => a.Count > 0).ToList();
        // One that is open already is only brought forward.
        if (same.Count == 0 || isOpen(account)) return null;
        same.RemoveAll(a => !isOpen(a.Account));
        if (same.Count == 0) return null;
        var most = same.MaxBy(a => a.Count);
        var names = string.Join(" and ", same.Select(a => $"“{(a.Account.IsDefault ? "Default" : a.Account.Name)}”"));
        return $"The Claude app of {names} is open and lists {(most.Count == 1 ? "a conversation" : $"{MessageNumbers.Count(most.Count)} conversations")} that this one lists too. "
            + "Don’t continue the same conversation in both: parts of it can be lost.";
    }

    private static bool IsApp(Account account) => account is { Provider: Provider.Claude, IsPlace: false, LimitsOnly: false, IsExport: false };
    private static HashSet<string> Listed(Account account) => ClaudeChats.InApp(account).Where(c => !c.Value.Archived).Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
