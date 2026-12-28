using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Which terminal opens. Used from the UI thread only.</summary>
internal sealed class UsualTerminal(IBackend backend) : Observable
{
    /// Those on this PC, and the chosen one also when it is gone.
    public IReadOnlyList<Choice<string>> Choices { get; private set; } = [];
    private string? key;
    private Task<string?> choosing = Task.FromResult<string?>(null);
    private int turns;
    public string? Key
    {
        get => key;
        // A list that is filled anew has nothing chosen for a moment.
        set
        {
            if (value is null || value == key) return;
            // At once, or going back to the last one would look like no change.
            key = value;
            _ = ChooseAsync(value);
        }
    }
    public string State => said();
    private Func<string> said = () => "";
    /// Unless it says why a choice wasn't saved.
    public bool SaysAgain { get; private set; } = true;
    private void Say(Func<string> its, bool saysAgain = true) { (said, SaysAgain) = (its, saysAgain); Changed(nameof(SaysAgain)); Changed(nameof(State)); }

    public async Task LookAsync()
    {
        await choosing;
        var turn = turns;
        try
        {
            var (found, chosen) = await Task.Run(() => (backend.FindTerminals(), backend.Terminal));
            // It is looked up again after that choice is saved.
            if (turn != turns) return;
            var offered = found.Select(t => new Choice<string>(t.Key, t.Name)).ToList();
            var isGone = found.All(t => t.Key != chosen);
            if (isGone) offered.Add(new(chosen, Phrase.Of($"{Terminals.NameOf(chosen)} (not found)")));
            if (!offered.SequenceEqual(Choices)) { Choices = offered; Changed(nameof(Choices)); }
            key = chosen;
            Changed(nameof(Key));
            Say(() => isGone ? Phrase.Of($"{Terminals.NameOf(chosen)} isn’t on this PC any more, so no terminal opens until you choose another one.") : "");
        }
        catch (Exception e) { Say(() => Problem.Describe(e, Phrase.Of("The terminals couldn’t be looked up."))); }
    }

    private async Task ChooseAsync(string chosen)
    {
        var turn = ++turns;
        var problem = await (choosing = SaveAsync(choosing, chosen));
        // Only the last choice shows what came of it.
        if (turn != turns) return;
        await LookAsync();
        if (turn != turns) return;
        // Also when what is shown is the old one again.
        if (problem is not null) Say(() => HiddenNames.Said(problem, Phrase.Of("The terminal couldn’t be saved.")), saysAgain: false);
    }

    private async Task<string?> SaveAsync(Task before, string chosen)
    {
        await before;
        try { await Task.Run(() => backend.Terminal = chosen); return null; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The choice couldn’t be saved.")); }
    }

    /// A text can be written in another way now.
    public void Again() => Changed("");
}
