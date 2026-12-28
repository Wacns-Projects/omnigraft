using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The person's own list of subscriptions, as it is on the disk. Used from the UI thread only.</summary>
internal sealed class SubscriptionList(IBackend backend)
{
    public event Action? Changed;

    private readonly SemaphoreSlim turn = new(1);
    /// The person's own list. Nothing in it comes from a service.
    public IReadOnlyList<Subscription> All { get; private set; } = [];
    /// Why the list can't be read, or empty.
    public string Problem { get; private set; } = "";

    public Task LoadAsync() => ChangeAsync(null);
    /// Adds it, or puts it in the place of the one it was made from. Returns what is wrong, or null.
    public Task<string?> SaveAsync(Subscription changed) => ChangeAsync(list =>
        list.Any(s => s.Id == changed.Id) ? list.Select(s => s.Id == changed.Id ? changed : s).ToList() : [.. list, changed]);
    public Task<string?> RemoveAsync(Subscription gone) => ChangeAsync(list => list.Where(s => s.Id != gone.Id).ToList());
    /// They stay when their account goes.
    public Task<string?> UntieAsync(AccountLink account) => ChangeAsync(list => list.Select(s => s.Account == account ? s with { Account = null } : s).ToList());

    /// One at a time and always from the file, so that no change undoes another.
    private async Task<string?> ChangeAsync(Func<IReadOnlyList<Subscription>, IReadOnlyList<Subscription>>? change)
    {
        await turn.WaitAsync();
        try
        {
            var list = await Task.Run(() =>
            {
                var saved = backend.LoadSubscriptions();
                if (change is null) return saved;
                backend.SaveSubscriptions(saved = change(saved));
                return saved;
            });
            Show(list, "");
            return null;
        }
        catch (Exception e)
        {
            var problem = App.Problem.Describe(e, change is null ? Phrase.Of("The list of subscriptions couldn’t be read.") : Phrase.Of("The list of subscriptions couldn’t be saved."));
            if (change is null) Show([], problem);
            return problem;
        }
        finally { turn.Release(); }
    }

    private void Show(IReadOnlyList<Subscription> list, string problem)
    {
        if (list.SequenceEqual(All) && problem == Problem) return;
        (All, Problem) = (list, problem);
        Changed?.Invoke();
    }
}
