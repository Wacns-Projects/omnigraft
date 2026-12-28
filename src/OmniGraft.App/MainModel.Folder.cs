using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Accounts in a folder that the person made themselves.</summary>
internal sealed partial class MainModel
{
    /// What is in it, or why it can't be used.
    public async Task<(PersonsFolder? Its, string Problem)> LookAtFolderAsync(Provider app, string folder)
    {
        try { return (await Task.Run(() => backend.LookAtFolder(app, folder)), ""); }
        catch (Exception e) { return (null, Problem.Describe(e, Phrase.Of("The folder can’t be read."))); }
    }

    /// Hands back what went wrong, or null.
    public async Task<string?> UseFolderAsync(PersonsFolder its, string name)
    {
        Account account;
        try { account = await Task.Run(() => backend.UseFolder(its.App, name, its.Folder)); }
        catch (Exception e) { return Problem.Describe(e, Phrase.Of("The account couldn’t be added.")); }
        Log(new(LogEvent.Added, account));
        // It would seem lost in a hidden app.
        Show(its.App, true);
        await LoadAsync();
        if (Rows.FirstOrDefault(r => r.Account.DataDir == account.DataDir) is { } row) _ = ReadUsageAsync(row);
        Say(() =>
        {
            var shown = HiddenNames.Name(account);
            return its.HasSignIn ? Phrase.Of($"Added “{shown}”. Its folder stays where it is.") : Phrase.Of($"Added “{shown}”. Its folder stays where it is. Choose “Sign in” in its menu next.");
        });
        return null;
    }
}
