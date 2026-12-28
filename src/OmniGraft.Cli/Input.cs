internal sealed record Input(string[] Words, HashSet<string> Options)
{
    public bool Has(string option) => Options.Contains(option);
}

internal sealed class UsageError(string message) : Exception(message);
