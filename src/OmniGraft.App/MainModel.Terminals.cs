using OmniGraft.Core;

namespace OmniGraft.App;

/// Opening a terminal as an account: where, and with what.
internal sealed partial class MainModel
{
    /// Returns what is wrong, or nothing. Both are said beside the account.
    public async Task<string?> OpenTerminalAsync(AccountRow row, string? folder = null, bool forRemote = false)
    {
        string? problem = null;
        try { RefuseWhileErasing(row.Account); await Task.Run(() => { if (forRemote) backend.OpenRemote(row.Account, folder!); else backend.OpenTerminal(row.Account, folder); }); }
        catch (Exception e) { problem = Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
        if (problem is null) row.SayOpened(() => forRemote ? Phrase.Of("Opened a terminal with remote control. Its address stands there.") : Phrase.Of("Opened a terminal.")); else row.Opened = problem;
        row.OpenedAt = now();
        return problem;
    }

    /// What is wrong, or null.
    public async Task<string?> OpenTemporaryAsync(Provider app, string folder)
    {
        try { await Task.Run(() => backend.OpenTemporary(app, folder)); return null; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
    }

    public Task<IReadOnlyList<PcNetwork>> NetworksAsync() => Task.Run(backend.Networks);
    public Task<IReadOnlyList<string>> FindProxiesAsync() => backend.FindProxiesAsync(quitting.Token);

    /// Asked once, as installing Linux needs a restart.
    public bool HasLinux => hasLinux ??= backend.HasLinux();
    private bool? hasLinux;
    public async Task<string?> OpenLinuxAsync(AccountRow row)
    {
        string? problem = null;
        try { RefuseWhileErasing(row.Account); await Task.Run(() => backend.OpenLinux(row.Account)); }
        catch (Exception e) { problem = Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
        if (problem is null) row.SayOpened(() => Phrase.Of("Opened a terminal in Linux.")); else row.Opened = problem;
        row.OpenedAt = now();
        return problem;
    }

    public Task<string> ReadLoginFileAsync(AccountRow row) => Task.Run(() => backend.ReadLoginFile(row.Account));
    /// Returns what is wrong, or null.
    public async Task<string?> SaveLoginFileAsync(AccountRow row, string text, string was, bool isBack = false)
    {
        try { RefuseWhileErasing(row.Account); await Task.Run(() => backend.SaveLoginFile(row.Account, text, was, isBack)); return null; }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The login file couldn’t be saved.")); }
    }

    public static string RepairQuestion => Phrase.Of("Repair the space that Codex runs commands in?\n\nIf another account has a setup that works, this one gets it. Otherwise ChatGPT makes a new one for all accounts when you open it next, and asks for administrator permission. Quit ChatGPT first. Conversations and sign-ins stay as they are.");
    public async Task RepairSandboxAsync(AccountRow row)
    {
        row.Opened = "";
        try
        {
            RefuseWhileErasing(row.Account);
            var asks = await Task.Run(() => backend.RepairSandbox(row.Account));
            row.SayOpened(() => asks ? Phrase.Of("Done. ChatGPT asks for administrator permission at its next start.") : Phrase.Of("Done. This account has the setup of another account now."));
        }
        catch (Exception e) { row.Opened = Problem.Describe(e, Phrase.Of("It couldn’t be repaired.")); }
        row.OpenedAt = now();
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
