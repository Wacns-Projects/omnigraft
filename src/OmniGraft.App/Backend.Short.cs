using OmniGraft.Core;

namespace OmniGraft.App;

/// Short commands and project folders.
internal partial interface IBackend
{
    ShortLook ShortOf(Account account);
    /// Null takes it away. Hands back the word that is there now, or that was removed. Nothing happens when it isn't the one shown any more, "" for none.
    string? SetShort(Account account, string? word, string shown);
    /// The word omnigraft itself, and whether terminals find it.
    ShortLook ItselfShort();
    void SetItselfShort(bool on);
    /// Only after the person agreed.
    void AddShortsToPath();
    /// True once after the installer made omnigraft known to terminals.
    bool TakeShortNews();
    IReadOnlyList<ProjectFolder> Projects();
    /// The nearest tied folder at or above this one.
    ProjectFolder? ProjectAt(Provider app, string folder);
    /// Hands back the names of other accounts that lost their tie to it.
    IReadOnlyList<string> TieProject(Account account, string folder);
    /// Only from this account. Says whether it was tied.
    bool UntieProject(Account account, string folder);
}

internal sealed partial class LiveBackend
{
    private ShortCommands Shorts => new(store);
    public ShortLook ShortOf(Account account) => Shorts.Look(account);
    public string? SetShort(Account account, string? word, string shown) => word is null ? Shorts.Remove(account, shown) : Shorts.Set(account, word, HookProgram, shown);
    public ShortLook ItselfShort() => Shorts.LookAtItself();
    public void SetItselfShort(bool on) { if (on) Shorts.SetItself(HookProgram); else Shorts.RemoveItself(); }
    public void AddShortsToPath() => Shorts.AddToPath();
    public bool TakeShortNews() => Shorts.TakeNews();
    /// For the installer.
    public void SetUpShorts() => Shorts.SetUp(HookProgram);
    public void RemoveShorts() => Shorts.RemoveAll(HookProgram);

    /// After an update, and for what still ran when it was taken away.
    public Task KeepShortsAsync() => Shorts.KeepFreshAsync(HookProgram, TimeSpan.FromMinutes(5));

    private ProjectFolders Tied => new(store);
    public IReadOnlyList<ProjectFolder> Projects() => Tied.All();
    public ProjectFolder? ProjectAt(Provider app, string folder) => Tied.At(app, folder);
    public IReadOnlyList<string> TieProject(Account account, string folder) => Tied.Tie(account, folder).From;
    public bool UntieProject(Account account, string folder) => Tied.Untie(account.Provider, folder, account);
}
