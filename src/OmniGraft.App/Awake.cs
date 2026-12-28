using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Keeps the PC from going to sleep while agents work, or for a time. Used from the UI thread only.</summary>
internal sealed class Awake(IBackend backend, Func<IReadOnlyList<Account>> accounts, Func<DateTimeOffset> now, Action<bool> save, CancellationToken quit) : Observable
{
    /// The choices besides a number of hours.
    public const int No = 0, WhileWorking = -1;
    /// One that says it works, but has written nothing for this long, may be stuck and must not keep the PC on for ever.
    internal static readonly TimeSpan Silent = TimeSpan.FromHours(3);

    private int choice;
    private DateTimeOffset until;
    private IDisposable? request;
    private bool looking;

    /// No, WhileWorking or a number of hours. Only WhileWorking is there again after a restart.
    public int Choice
    {
        get => choice;
        set
        {
            if (choice == value && value <= 0) return;
            choice = value;
            until = now().AddHours(Math.Max(0, value));
            Status = value switch { No => "", WhileWorking => Phrase.Of("Looking…"), _ => UntilThen };
            Keep(value > 0);
            Changed();
            save(choice == WhileWorking);
            if (choice == WhileWorking) Begun = LookAsync();
        }
    }
    /// The look that a choice began.
    internal Task Begun { get; private set; } = Task.CompletedTask;
    /// Beside the choice: whether the PC stays awake now, and why.
    public string Status { get; private set => Set(ref field, value); } = "";

    /// Another clock was chosen.
    public void TimesChanged() { if (choice > 0) Status = UntilThen; }
    private string UntilThen => Phrase.Of($"The PC stays awake until {Wording.At(until, now())}.");

    /// Has to be called every moment while it is on.
    public async Task LookAsync()
    {
        if (choice > 0)
        {
            if (now() >= until) Choice = No;
            return;
        }
        if (choice != WhileWorking || looking || quit.IsCancellationRequested) return;
        looking = true;
        try
        {
            var all = accounts();
            var found = await Task.Run(() => backend.Agents(all, quit), quit);
            if (choice != WhileWorking) return;
            var working = found.Count(a => (a.State == AgentState.Working || a.Otherwise == AgentState.Working) && now() - (a.Written ?? a.Since) < Silent);
            Keep(working > 0);
            if (choice == WhileWorking) Status = working == 0 ? Phrase.Of("No agent is working, so the PC can go to sleep.") : Phrase.Count(working, $"The PC stays awake while 1 agent works.", $"The PC stays awake while {Wording.Plain(working):count} agents work.");
        }
        catch (OperationCanceledException) { }
        // It stays as it is until the next look.
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { looking = false; }
    }

    private void Keep(bool on)
    {
        if (!on) { request?.Dispose(); request = null; }
        else if (request is null)
            try { request = backend.KeepAwake(); }
            catch (Exception e) { choice = No; Changed(nameof(Choice)); Status = App.Problem.Describe(e, Phrase.Of("Windows didn’t allow it.")); }
    }
}
