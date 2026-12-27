namespace OmniGraft.Core;

/// <summary>What tells whose limits an entry uses up. Source is the sign-in its figures were read with, and ReadAs that sign-in then.</summary>
public sealed record LimitUser(Account Account, SignIn? SignIn, string? Allowance = null, string? Source = null, bool HasFigures = false, ClaudeLogin? ReadAs = null)
{
    /// What the sign-in itself says goes first, as that is known before anything is read.
    public string? Shares => Account.Paused ? null : SignIn?.Allowance ?? Allowance;

    /// The Claude sign-in whose limits the entry shows, or would show. Null when that isn't certain.
    public ClaudeLogin? Login()
    {
        if (Account.Paused || SignIn?.Claude is not { } both) return null;
        var login = both.Of(SourceOf(both));
        // Its figures can be from before somebody else signed in.
        return !HasFigures || login is not null && ReadAs?.IsSame(login) == true ? login : null;
    }

    public string? SourceOf(ClaudeLogins both) => Source ?? LimitSource.Known(Account.ReadFrom)
        ?? (both.Command is null ? LimitSource.App : both.App is null ? LimitSource.Command : null);
}

/// <summary>Which entries of an app use up one allowance. Only what is certain counts: entries that can't be told apart or matched stay apart.</summary>
public static class SharedLimits
{
    public static bool Share(LimitUser a, LimitUser b) => a.Shares is { } whose && whose == b.Shares || a.Login() is { } one && b.Login() is { } other && one.IsSame(other);

    /// The entry itself and all that share its allowance, in the order given. Two can be joined by a third one.
    public static List<T> Of<T>(T its, IReadOnlyList<T> all, Func<T, LimitUser> user) where T : class
    {
        List<T> same = [its];
        for (var i = 0; i < same.Count; i++) same.AddRange(all.Where(a => !same.Contains(a) && Share(user(same[i]), user(a))).ToList());
        return same.Count == 1 ? same : all.Where(same.Contains).ToList();
    }
}
