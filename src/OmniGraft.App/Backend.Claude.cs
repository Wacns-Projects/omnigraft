using OmniGraft.Core;

namespace OmniGraft.App;

/// How Claude updates itself: whether it may, and what an update of its .exe version left closed.
internal partial interface IBackend
{
    /// Null for a copy with a folder of its own, which leaves the settings of Claude alone.
    ClaudeStopState? ClaudeStop();
    /// Both ask Windows for an administrator. False when the person said no there.
    Task<bool> StopClaudeUpdatesAsync();
    Task<bool> LetClaudeUpdateAsync();
    /// The version that a Claude of the .exe kind went to when it ended to update itself. Null when it ended for another reason, as far as its files say.
    Version? ClaudeUpdatedTo(ClaudeMain ended, DateTimeOffset at);
}

internal sealed partial class LiveBackend
{
    private ClaudeStop? Stop => ClaudePolicy.OfThisPerson() is { } policy ? new(policy, store.Root) : null;
    public ClaudeStopState? ClaudeStop() => Stop?.Look();
    public Task<bool> StopClaudeUpdatesAsync() => Stop!.StopAsync();
    public Task<bool> LetClaudeUpdateAsync() => Stop!.UndoAsync();
    public Version? ClaudeUpdatedTo(ClaudeMain ended, DateTimeOffset at) => Apps.FindDesktop(Provider.Claude) is { AppUserModelId: null } app ? SquirrelRestart.To(Path.GetDirectoryName(app.Exe)!, ended, at) : null;
}

internal partial class DemoBackend
{
    public bool StopsClaude { get; init; }
    public ClaudeStopState? ClaudeStop() => StopsClaude ? ClaudeStopState.Stopped : ClaudeStopState.Updates;
    public Task<bool> StopClaudeUpdatesAsync() => throw new GraftException(Phrase.Of("The demo changes nothing in Windows."));
    public Task<bool> LetClaudeUpdateAsync() => StopClaudeUpdatesAsync();
    public Version? ClaudeUpdatedTo(ClaudeMain ended, DateTimeOffset at) => null;
}
