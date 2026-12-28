using OmniGraft.Core;

namespace OmniGraft.App;

/// Opening a terminal as an account: where, and with what.
internal sealed partial class MainModel
{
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
