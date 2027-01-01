using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A list in a file, as the window has it. One change is saved after another, and one that can't be saved doesn't count. Used from the UI thread only.</summary>
internal sealed class SavedList<T>(Func<IReadOnlyList<T>> load, Action<IReadOnlyList<T>> save, Func<string> unread, Func<string> unsaved, Action show)
{
    private readonly SemaphoreSlim turn = new(1, 1);
    private bool isLoaded;
    public IReadOnlyList<T> All { get; private set; } = [];
    /// Why it couldn't be read, or "". Nothing is saved then.
    public string Problem { get; private set; } = "";

    public async Task LoadAsync()
    {
        await turn.WaitAsync(CancellationToken.None);
        try { (All, Problem) = (await Task.Run(load), ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { (All, Problem) = ([], App.Problem.Describe(e, unread())); }
        finally { turn.Release(); }
        isLoaded = true;
        show();
    }

    public async Task<string?> ChangeAsync(Func<IReadOnlyList<T>, IReadOnlyList<T>> change)
    {
        if (!isLoaded) await LoadAsync();
        await turn.WaitAsync(CancellationToken.None);
        var before = All;
        try
        {
            if (Problem.Length > 0) return Problem;
            var next = All = change(All);
            await Task.Run(() => save(next), CancellationToken.None);
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { All = before; return App.Problem.Describe(e, unsaved()); }
        finally { turn.Release(); show(); }
    }
}
