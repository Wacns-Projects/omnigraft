namespace OmniGraft.Core;

/// <summary>Whether an account is signed in, and as whom. Null means it can't be told.</summary>
public sealed record SignIn(bool? SignedIn, string? Email)
{
    /// Reads local files only. Never throws.
    public static SignIn Read(Account account) => throw new NotImplementedException();
}
