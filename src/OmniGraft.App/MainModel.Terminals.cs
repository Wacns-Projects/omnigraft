using OmniGraft.Core;

namespace OmniGraft.App;

/// Which terminal opens, where, and with what.
internal sealed partial class MainModel
{
    /// Those on this PC, and the chosen one also when it is gone.
    public IReadOnlyList<Choice<string>> TerminalChoices { get; private set; } = [];
    private string? terminal;
    private Task<string?> choosing = Task.FromResult<string?>(null);
    private int choices;
    public string? Terminal
    {
        get => terminal;
        // A list that is filled anew has nothing chosen for a moment.
        set
        {
            if (value is null || value == terminal) return;
            // At once, or going back to the last one would look like no change.
            terminal = value;
            _ = ChooseTerminalAsync(value);
        }
    }
    public string TerminalState => terminalState();
    private Func<string> terminalState = () => "";
    /// Unless it says why a choice wasn't saved.
    public bool TerminalSaysAgain { get; private set; } = true;
    private void SayTerminal(Func<string> its, bool saysAgain = true) { (terminalState, TerminalSaysAgain) = (its, saysAgain); Changed(nameof(TerminalSaysAgain)); Changed(nameof(TerminalState)); }

    public async Task LookForTerminalsAsync()
    {
        await choosing;
        var turn = choices;
        try
        {
            var (found, chosen) = await Task.Run(() => (backend.FindTerminals(), backend.Terminal));
            // It is looked up again after that choice is saved.
            if (turn != choices) return;
            var offered = found.Select(t => new Choice<string>(t.Key, t.Name)).ToList();
            var isGone = found.All(t => t.Key != chosen);
            if (isGone) offered.Add(new(chosen, Phrase.Of($"{Terminals.NameOf(chosen)} (not found)")));
            if (!offered.SequenceEqual(TerminalChoices)) { TerminalChoices = offered; Changed(nameof(TerminalChoices)); }
            terminal = chosen;
            Changed(nameof(Terminal));
            SayTerminal(() => isGone ? Phrase.Of($"{Terminals.NameOf(chosen)} isn’t on this PC any more, so no terminal opens until you choose another one.") : "");
        }
        catch (Exception e) { SayTerminal(() => Problem.Describe(e, Phrase.Of("The terminals couldn’t be looked up."))); }
    }

    private async Task ChooseTerminalAsync(string key)
    {
        var turn = ++choices;
        var problem = await (choosing = SaveTerminalAsync(choosing, key));
        // Only the last choice shows what came of it.
        if (turn != choices) return;
        await LookForTerminalsAsync();
        if (turn != choices) return;
        // Also when what is shown is the old one again.
        if (problem is not null) SayTerminal(() => HiddenNames.Said(problem, Phrase.Of("The terminal couldn’t be saved.")), saysAgain: false);
    }

    private async Task<string?> SaveTerminalAsync(Task before, string key)
    {
        await before;
        try { await Task.Run(() => backend.Terminal = key); return null; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The choice couldn’t be saved.")); }
    }

    /// Returns what is wrong, or nothing. Both are said beside the account.
    public async Task<string?> OpenTerminalAsync(AccountRow row, string? folder = null)
    {
        string? problem = null;
        try { RefuseWhileErasing(row.Account); await Task.Run(() => backend.OpenTerminal(row.Account, folder)); }
        catch (Exception e) { problem = Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
        if (problem is null) row.SayOpened(() => Phrase.Of("Opened a terminal.")); else row.Opened = problem;
        row.OpenedAt = now();
        return problem;
    }

    /// The last ones, each with what is wrong with it now, and the usual one of this account.
    public Task<(IReadOnlyList<(string Folder, string? Problem)> Last, string Usual)> TerminalFoldersAsync(AccountRow row) => Task.Run(() =>
        ((IReadOnlyList<(string, string?)>)[.. backend.TerminalFolders().Select(f => (f, backend.FolderProblem(f)))], backend.StartOf(row.Account).Folder));

    public async Task<string?> ForgetTerminalFoldersAsync()
    {
        try { await Task.Run(backend.ForgetTerminalFolders); return null; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The folders couldn’t be forgotten.")); }
    }

    public Task<string?> FolderProblemAsync(string folder) => Task.Run(() => backend.FolderProblem(folder));

    public Task<AccountStart> StartOfAsync(AccountRow row) => Task.Run(() => backend.StartOf(row.Account));

    public async Task<string?> SaveStartAsync(AccountRow row, AccountStart start)
    {
        try { await Task.Run(() => backend.SaveStart(row.Account, start)); return null; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The options couldn’t be saved.")); }
    }
}
