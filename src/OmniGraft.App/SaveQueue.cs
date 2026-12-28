namespace OmniGraft.App;

/// <summary>What is written in the background, one after the other, so that the newest is what stays. Used from the UI thread only.</summary>
internal sealed class SaveQueue
{
    /// Finished when all that was added so far is on the disk.
    public Task Done { get; private set; } = Task.CompletedTask;

    /// What fails is left out. The next start then only shows less.
    public void Add(Action action) => Done = Done.ContinueWith(_ => { try { action(); } catch (Exception) { } }, TaskScheduler.Default);

    /// Off the window's thread, as another program can hold the file for seconds. In order, so that one that is still being saved isn't missing or comes back.
    public async Task<T> InTurn<T>(Func<T> action)
    {
        var (result, problem) = (default(T), (Exception?)null);
        Add(() => { try { result = action(); } catch (Exception e) { problem = e; } });
        await Done;
        if (problem is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(problem);
        return result!;
    }
}
