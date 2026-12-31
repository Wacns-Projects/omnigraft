using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    /// The account as the window saw it, each time something about it was saved.
    public List<Account> DescribedFrom { get; } = [];
    public Exception? DescribeProblem { get; set; }
    /// What a command made of the note since.
    public string? NoteMeanwhile { get; set; }
    public Dictionary<string, string> Shorts { get; } = [];
    public bool IsInPath { get; set; }
    public bool CanAddToPath { get; set; } = true;
    public Exception? ShortProblem { get; set; }
    public ShortLook ShortOf(Account account) => new(Shorts.GetValueOrDefault(account.Name) ?? "", "claude-" + account.Name, @"C:\made up\short-commands", IsInPath, CanAddToPath, null);
    /// What the window said that it showed.
    public List<string> ShortsShown { get; } = [];
    /// While a short command is saved or a folder is tied, on another thread.
    public Action? Shortening { get; set; }
    public string? SetShort(Account account, string? word, string shown)
    {
        Shortening?.Invoke();
        if (ShortProblem is { } e) throw e;
        ShortsShown.Add(shown);
        if (shown != Shorts.GetValueOrDefault(account.Name, "")) throw new GraftException($"It is {Shorts[account.Name]} by now.");
        if (word is null) Shorts.Remove(account.Name); else Shorts[account.Name] = word;
        return word;
    }
    public bool HasItself { get; set; }
    public string? ItselfElsewhere { get; set; }
    public ShortLook ItselfShort() => new(HasItself ? "omnigraft" : "", "omnigraft", @"C:\made up\short-commands", IsInPath, CanAddToPath, HasItself ? ItselfProblem : null, ItselfElsewhere);
    public string? ItselfProblem { get; set; }
    /// Whether adding the word mends what was wrong with it.
    public bool IsMended { get; set; } = true;
    public List<bool> ItselfSet { get; } = [];
    public void SetItselfShort(bool on) { if (ShortProblem is { } e) throw e; ItselfSet.Add(on); HasItself = on; if (on && IsMended) ItselfProblem = null; }
    public void AddShortsToPath() { if (ShortProblem is { } e) throw e; IsInPath = true; }
    public TabLook TabIs { get; set; } = new([new("PowerShell 7", false, null)], true);
    public Exception? TabProblem { get; set; }
    public TabLook Tab() => TabIs;
    public void SetTab(bool on) { if (TabProblem is { } e) throw e; TabIs = TabIs with { IsOurs = on, Shells = [.. TabIs.Shells.Select(s => s with { HasLine = on && s.Problem is null })] }; }
    public List<ProjectFolder> Tied { get; } = [];
    public Exception? ProjectsProblem { get; set; }
    public IReadOnlyList<ProjectFolder> Projects() => ProjectsProblem is { } e ? throw e : Tied;
    public Account? Preferred { get; set; }
    public bool IsPreferred(Account account) => Preferred == account;
    public void Prefer(Account account, bool on) { if (ShortProblem is { } e) throw e; Preferred = on ? account : null; }
    public ProjectFolder? ProjectAt(Provider app, string folder) => Tied.Find(p => p.App == app && p.Folder == folder);
    /// Other ways into a folder.
    public Dictionary<string, string> Links { get; } = [];
    public IReadOnlyList<string> TieProject(Account account, string folder)
    {
        Shortening?.Invoke();
        if (folder.Contains("gone")) throw new GraftException("It is gone.");
        var before = Tied.FindAll(p => p.App == account.Provider && (p.Folder == folder || p.Folder == Links.GetValueOrDefault(folder)));
        Tied.RemoveAll(before.Contains);
        Tied.Add(new(account.Provider, folder, account, account.Name));
        return [.. before.Where(p => p.Name != account.Name).Select(p => p.Name)];
    }
    public bool UntieProject(Account account, string folder)
    {
        if (Tied.Find(p => p.App == account.Provider && p.Folder == folder) is not { } its) return false;
        return its.Account?.Created == account.Created ? Tied.Remove(its) : throw new GraftException($"It is tied to “{its.Name}” by now.");
    }
}
