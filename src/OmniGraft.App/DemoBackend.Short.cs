using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    private readonly Dictionary<string, string> shorts = [];
    private List<ProjectFolder>? projects;
    /// For the pictures: "", "short-path", "short-none", "short-problem", "short-other" (another omnigraft comes first) or "short-missing" (its file is gone).
    public string ShortView { get; init; } = "";
    private bool? isInPath;

    public ShortLook ShortOf(Account account)
    {
        var suggested = $"{Apps.CliName(account.Provider)}-{account.Name.ToLowerInvariant()}";
        return new(shorts.GetValueOrDefault(Id(account)) ?? (ShortView == "short-none" ? "" : suggested), suggested, @"C:\Users\you\.omnigraft\short-commands", isInPath ?? ShortView != "short-path", true,
            ShortView == "short-problem" ? Phrase.Of($"Terminals start another program of that name instead: {$@"C:\Tools\{suggested}.cmd"}. Choose another name.") : null);
    }

    public string? SetShort(Account account, string? word, string shown) => shorts[Id(account)] = word ?? "";
    private bool? hasItself;
    public ShortLook ItselfShort() => new(hasItself ?? ShortView is "" or "short" or "short-other" or "short-missing" ? "omnigraft" : "", "omnigraft", @"C:\Users\you\.omnigraft\short-commands", isInPath ?? ShortView is not ("short-path" or "short-none"), true,
        hasItself is not null ? null : ShortView == "short-other" ? Phrase.Of($"Terminals start another omnigraft instead: {Path.Combine(@"C:\Tools", "omnigraft.exe")}.") : ShortView == "short-missing" ? Phrase.Of("The file of omnigraft is missing or was replaced. Add it again.") : null,
        hasItself is null && ShortView == "short-other" ? @"C:\Tools\omnigraft.exe" : null);
    public void SetItselfShort(bool on) => hasItself = on;
    public void AddShortsToPath() => isInPath = true;
    private bool? hasTab;
    public TabLook Tab() => new([new("PowerShell 7", hasTab ?? ShortView is not ("short-path" or "short-none"), null), new("Windows PowerShell 5.1", false, Phrase.Of("it isn’t allowed to run scripts", "PowerShell"))], true);
    public void SetTab(bool on) => hasTab = on;

    public IReadOnlyList<ProjectFolder> Projects()
    {
        lock (gate) return projects ??= ShortView == "short-none" ? [] : [.. accounts.Where(a => !a.IsDefault).Take(1).SelectMany(a => (ShortView == "short-problem" ? new[] { @"D:\Client A\src", @"D:\Client B\src" } : [@"C:\Projects\website", @"C:\Work\A client with a long name\Applications and services\billing"]).Select(f => new ProjectFolder(a.Provider, f, a, a.Name)))];
    }

    private readonly HashSet<Account> preferred = [];
    public bool IsPreferred(Account account) => preferred.Contains(account);
    public void Prefer(Account account, bool on) { preferred.RemoveWhere(a => a.Provider == account.Provider); if (on) preferred.Add(account); }
    public ProjectFolder? ProjectAt(Provider app, string folder) => Projects().FirstOrDefault(p => p.App == app && Files.Same(p.Folder, folder));
    public IReadOnlyList<string> TieProject(Account account, string folder)
    {
        var before = Projects().Where(p => p.App == account.Provider && Files.Same(p.Folder, folder)).ToList();
        projects = [.. Projects().Except(before), new(account.Provider, folder, account, account.Name)];
        return [.. before.Where(p => p.Name != account.Name).Select(p => p.Name)];
    }
    public bool UntieProject(Account account, string folder) { projects = [.. Projects().Where(p => p.App != account.Provider || !Files.Same(p.Folder, folder))]; return true; }
}
