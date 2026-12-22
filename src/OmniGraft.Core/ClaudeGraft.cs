namespace OmniGraft.Core;

/// <summary>Finds the profiles Claude Graft made, so they can be used where they are.</summary>
public static class ClaudeGraft
{
    public sealed record Profile(string Name, string DataDir);

    public static IReadOnlyList<Profile> Find() => throw new NotImplementedException();
}
