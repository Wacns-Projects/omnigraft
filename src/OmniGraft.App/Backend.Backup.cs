using OmniGraft.Core;

namespace OmniGraft.App;

internal partial interface IBackend { IBackups Backups { get; } }

internal sealed partial class LiveBackend
{
    private Backups? backups;
    private Readers Reading { get; } = new();
    public Backups Backups => backups ??= new(store) { TakeOutside = TakeOutside, StuckOutside = StuckOutside, SendReadersAway = Reading.SendAway, LetReadersBack = Reading.LetBack };
    IBackups IBackend.Backups => Backups;

    private IReadOnlyList<string> StuckOutside() => [.. Hooks.Stuck().Select(s => $"{Phrase.Of($"OmniGraft couldn’t take its entry out of {s.File}.")} {s.Problem}")];

    /// As before OmniGraft is uninstalled, while the records of it are still there.
    private void TakeOutside()
    {
        using var ends = HookListen.EndAll(HookProgram);
        if (RemoveHooks() is { Count: > 0 } left)
            throw new GraftException(Phrase.Count(left.Count, $"OmniGraft couldn’t take its entry out of a settings file of Claude Code or Codex. Turn off answering agents in Settings, Agents, then try again.",
                $"OmniGraft couldn’t take its entry out of {Numbers.Count(left.Count):count} settings files of Claude Code or Codex. Turn off answering agents in Settings, Agents, then try again."));
        RemoveShorts();
        // A copy with accounts of its own must not change how the installed one starts.
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is null or "" && StartsWithWindows) StartsWithWindows = false;
    }
}
