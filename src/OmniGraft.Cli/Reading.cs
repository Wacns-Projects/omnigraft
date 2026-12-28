using OmniGraft.Core;

internal sealed record Reading(Account Account, UsageReport Usage, string? Error);

/// <summary>Reports at once and in order, which Progress doesn't.</summary>
internal sealed class Direct(Action<double> report) : IProgress<double>
{
    public void Report(double value) => report(value);
}
