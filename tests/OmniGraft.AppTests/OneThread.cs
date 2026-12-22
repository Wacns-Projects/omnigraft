namespace OmniGraft.AppTests;

/// <summary>Runs one thing at a time, like the app's window thread. Without it, a test's awaits continue on
/// any thread, and the model is changed by two at once, which never happens in the app.</summary>
internal sealed class OneThread : SynchronizationContext
{
    [ThreadStatic] private static bool here;
    private readonly TaskScheduler one = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;

    public override void Post(SendOrPostCallback action, object? state) => Task.Factory.StartNew(() =>
    {
        var before = Current;
        SetSynchronizationContext(this);
        here = true;
        try { action(state); }
        finally { here = false; SetSynchronizationContext(before); }
    }, CancellationToken.None, TaskCreationOptions.DenyChildAttach, one);

    public override void Send(SendOrPostCallback action, object? state) => throw new NotSupportedException();
    public override SynchronizationContext CreateCopy() => this;

    /// Neither Current, which xUnit wraps in its own, nor the current task, which .NET hides from a step that
    /// continues straight after another, can tell this.
    public static bool IsHere => here;
}
