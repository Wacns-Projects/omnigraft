using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Copies of conversations that Claude Code is about to delete. Used from the UI thread only.</summary>
internal sealed class OldChats(IBackend backend, Settings settings, Func<bool> mayLook, Func<IReadOnlyList<Account>> accounts, Action<Action> choose, Func<DateTimeOffset> now, CancellationToken quit) : Observable
{
    public bool IsOn { get => settings.KeepOldChats; set { choose(() => settings.KeepOldChats = value); (last, isAsked) = (null, value); if (value) _ = LookAsync(); else Say(() => ""); } }
    /// What the last look for old conversations did, beside the choice.
    public string State => said();
    private Func<string> said = () => "";
    private void Say(Func<string> its) { said = its; Changed(nameof(State)); }
    private DateTimeOffset? last;
    private bool isAsked;
    public bool IsAtWork { get; private set; }
    /// Raised when the person turned it on and there is an answer, and when a look by itself has a new problem.
    public event Action? Answered;
    private static readonly TimeSpan LooksEvery = TimeSpan.FromHours(6);

    public async Task LookAsync()
    {
        if (IsAtWork || !settings.KeepOldChats || !mayLook() || last is { } then && (now() - then).Duration() < LooksEvery) return;
        (IsAtWork, last) = (true, now());
        try
        {
            var (all, cancel) = (accounts(), quit);
            var count = await Task.Run(() => backend.KeepOldChats(all, cancel), cancel);
            var at = now();
            Say(() => count == 0 ? Phrase.Of($"Last looked {Wording.At(at, at)}: nothing new to keep.")
                : Phrase.Count(count, $"Last looked {Wording.At(at, at)}: 1 copy was made.", $"Last looked {Wording.At(at, at)}: {Numbers.Count(count):count} copies were made."));
        }
        // Sent away while something was erased, so it begins again soon.
        catch (OperationCanceledException) { last = null; }
        catch (Exception e)
        {
            var before = State;
            Say(() => Problem.Describe(e, Phrase.Of("Copies couldn’t be made.")));
            isAsked |= State != before;
        }
        finally { IsAtWork = false; }
        if (!isAsked || State.Length == 0) return;
        isAsked = false;
        Answered?.Invoke();
    }

    /// The choice can have come from elsewhere, or a text can be written in another way now.
    public void Again() => Changed("");
}
