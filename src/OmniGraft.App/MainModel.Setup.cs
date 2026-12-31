using OmniGraft.Core;

namespace OmniGraft.App;

/// What accounts have in common of their setup, and where their files are.
internal sealed partial class MainModel
{
    public IReadOnlyList<AccountRow> SetupSources(AccountRow row) => !SetupShare.CanGet(row.Account) ? [] : [.. AllRows.Where(r => r != row && r.Provider == row.Provider && SetupShare.CanUse(r.Account))];
    /// Also when that one was removed, so that its own can come back.
    public bool HasSetupOfAnother(AccountRow row) => SetupShare.CanGet(row.Account) && backend.SetupOf(row.Account) is not null;
    public Task<(Account? From, SetupParts Parts)?> SetupOfAsync(AccountRow row) => Task.Run(() => backend.SetupOf(row.Account));

    /// What came of it, beside the button.
    public async Task<string> UseSetupAsync(AccountRow row, AccountRow? from, SetupParts parts)
    {
        try
        {
            RefuseWhileErasing(row.Account);
            await Task.Run(() => backend.UseSetup(row.Account, from?.Account, parts));
            return from is null ? Phrase.Of("It has its own setup again.") : Phrase.Of("Saved. It is brought up to date each time you open the account.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The setup couldn’t be changed.")); }
    }

    public Task<(string Project, string Location)> ProjectOfAsync(AccountRow row) => Task.Run(() => backend.ProjectOf(row.Account));
    /// What came of it, beside the button.
    public async Task<string> SaveProjectAsync(AccountRow row, string project, string location)
    {
        try
        {
            RefuseWhileErasing(row.Account);
            await Task.Run(() => backend.SaveProject(row.Account, project, location));
            return project.Trim().Length == 0 ? Phrase.Of("Saved. No project is offered any more.") : Phrase.Of("Saved. It is offered at the next sign-in.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The project couldn’t be saved.")); }
    }

    public bool CanMoveFiles(AccountRow row) => backend.CanMoveFiles(row.Account);
    public string? PlaceOf(AccountRow row) => backend.PlaceOf(row.Account);
    public async Task MoveFilesAsync(AccountRow row, string? to)
    {
        row.SayOpened(() => Phrase.Of("Moving its files. This can take some minutes. Don’t open the account meanwhile."));
        row.OpenedAt = now();
        try
        {
            RefuseWhileErasing(row.Account);
            await Task.Run(() => backend.MoveFiles(row.Account, to, quitting.Token));
            row.SayOpened(() => to is null ? Phrase.Of("Its files are back in OmniGraft’s folder.") : Phrase.Of("Its files were moved."));
        }
        catch (OperationCanceledException) { row.Opened = ""; }
        catch (Exception e) when (e is not OutOfMemoryException) { row.Opened = Problem.Describe(e, Phrase.Of("The files couldn’t be moved.")); }
        row.OpenedAt = now();
    }
}
