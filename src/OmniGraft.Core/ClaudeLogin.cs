namespace OmniGraft.Core;

/// <summary>What tells one Claude sign-in from another, as marks that can't be turned back. Only to compare entries on this PC with. Never shown or sent.
/// Who is the account together with its organisation, as a team has one allowance for each person. It is null when the sign-in doesn't name both.
/// Token is the access token itself, which another tool can have copied. It changes every few hours.</summary>
public sealed record ClaudeLogin(string? Who, string? Token)
{
    /// False also when it can't be told.
    public bool IsSame(ClaudeLogin other) => Who is not null && Who == other.Who || Token is not null && Token == other.Token;
    /// Two access tokens that differ say nothing, as each sign-in to one account has its own.
    public bool IsAnother(ClaudeLogin other) => Who is not null && other.Who is not null && Who != other.Who && !IsSame(other);
}

/// <summary>The two sign-ins of a Claude entry. Null means that there is none.</summary>
public sealed record ClaudeLogins(ClaudeLogin? App, ClaudeLogin? Command)
{
    public ClaudeLogin? Of(string? source) => source switch { LimitSource.App => App, LimitSource.Command => Command, _ => null };
}
