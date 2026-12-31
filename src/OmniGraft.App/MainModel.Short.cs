using OmniGraft.Core;

namespace OmniGraft.App;

/// The short command and the project folders of an account. Each change returns what is wrong, or nothing. With names hidden, the window for them asks before
/// it opens, so an answer keeps the word and the folder it is about. Only another account isn't named in it.
internal sealed partial class MainModel
{
    public Task<ShortLook> ShortOfAsync(AccountRow row) => Task.Run(() => backend.ShortOf(row.Account));
    /// <param name="shown">The word that the person saw.</param>
    public Task<string?> SetShortAsync(AccountRow row, string? word, string shown) => TryAsync(() => backend.SetShort(row.Account, word, shown), Phrase.Of("The short command couldn’t be changed."));
    public Task<ShortLook> ItselfShortAsync() => Task.Run(backend.ItselfShort);
    public Task<string?> SetItselfShortAsync(bool on) => TryAsync(() => backend.SetItselfShort(on), Phrase.Of("The word omnigraft couldn’t be changed."));
    public Task<string?> AddShortsToPathAsync() => TryAsync(backend.AddShortsToPath, Phrase.Of("The PATH couldn’t be changed."));
    /// The installer changed something for the person without asking, so it is said once, with the place to undo it.
    public async Task TellOfCommandAsync()
    {
        try { if (!await Task.Run(backend.TakeShortNews)) return; }
        catch (Exception e) when (e is not OutOfMemoryException) { return; }
        var tab = false;
        try { tab = await Task.Run(backend.Tab) is { IsOn: true, IsOurs: true }; }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        Say(tab ? Phrase.Of("You can type omnigraft in every new terminal, and Tab completes it in PowerShell. The installer added its folder to your PATH and one line to your PowerShell profile. To take either out, turn it off in Settings, under Windows and updates.")
            : Phrase.Of("You can type omnigraft in every new terminal. The installer added its folder to your PATH. To take it out, turn it off in Settings, under Windows and updates."));
    }
    public Task<TabLook> TabAsync() => Task.Run(backend.Tab);
    public Task<string?> SetTabAsync(bool on) => TryAsync(() => backend.SetTab(on), Phrase.Of("Your PowerShell profile couldn’t be changed."));

    /// With the names of the other accounts that it was tied to until now.
    public async Task<(string? Problem, IReadOnlyList<string> From)> TieProjectAsync(AccountRow row, string folder)
    {
        IReadOnlyList<string> from = [];
        return (await TryAsync(() => from = backend.TieProject(row.Account, folder), Phrase.Of("The folder couldn’t be tied to this account.")), from);
    }
    public Task<string?> UntieProjectAsync(AccountRow row, string folder) => TryAsync(() => { if (!backend.UntieProject(row.Account, folder)) throw new GraftException(Phrase.Of($"{folder} was untied meanwhile.")); }, Phrase.Of("The folder couldn’t be untied."), text => HiddenNames.Said(text, Phrase.Of("This folder is tied to another account by now, so nothing was changed.")));

    /// The folders of this account with what is wrong with each, and which of the others are tied to another account.
    public Task<(IReadOnlyList<(string Folder, string? Problem)> Own, IReadOnlyDictionary<string, string> Others)> TiedFoldersAsync(AccountRow row, IReadOnlyList<string> others) => Task.Run(() =>
        ((IReadOnlyList<(string, string?)>)[.. backend.Projects().Where(p => IsOf(p, row.Account)).Select(p => (p.Folder, backend.FolderProblem(p.Folder)))],
            (IReadOnlyDictionary<string, string>)others.Distinct().Select(f => (Folder: f, Tied: backend.ProjectAt(row.Provider, f))).Where(f => f.Tied is not null && !IsOf(f.Tied, row.Account)).ToDictionary(f => f.Folder, f => f.Tied!.Name)));

    public Task<bool> IsPreferredAsync(AccountRow row) => Task.Run(() => backend.IsPreferred(row.Account));
    public Task<string?> PreferAsync(AccountRow row, bool on) => TryAsync(() => backend.Prefer(row.Account, on), Phrase.Of("This couldn’t be saved."));

    private static bool IsOf(ProjectFolder project, Account account) => project.App == account.Provider && project.Account is { } its && its.Created == account.Created && its.DataDir == account.DataDir;

    private static async Task<string?> TryAsync(Action change, string failed, Func<string, string>? shown = null)
    {
        try { await Task.Run(change); return null; }
        catch (GraftException e) { return shown?.Invoke(e.Message) ?? e.Message; }
        catch (Exception e) { return Problem.Describe(e, failed); }
    }
}
