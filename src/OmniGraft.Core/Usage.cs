namespace OmniGraft.Core;

/// <summary>Reads an account's usage limits from the service that sets them.</summary>
public static class Usage
{
    /// Throws GraftException with a message for the person when it can't be read.
    public static Task<IReadOnlyList<Limit>> ReadAsync(Account account, CancellationToken cancel = default) =>
        throw new NotImplementedException();
}
