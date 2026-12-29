using OmniGraft.Core;

namespace OmniGraft.App;

/// Whether Claude may update itself.
internal sealed partial class MainModel
{
    public Task<ClaudeStopState?> ClaudeStopAsync() => Task.Run(backend.ClaudeStop);

    /// False when the person said no to Windows. The list says it too, so it looks again.
    public async Task<bool> SetClaudeStopAsync(bool stops)
    {
        try { return await Task.Run(() => stops ? backend.StopClaudeUpdatesAsync() : backend.LetClaudeUpdateAsync()); }
        finally { await PollAsync(); }
    }
}
