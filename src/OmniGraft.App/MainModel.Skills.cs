using OmniGraft.Core;

namespace OmniGraft.App;

/// Skills from the internet, updates, commands that are put together, and sets.
internal sealed partial class MainModel
{
    /// Downloads and updates, which a restart would cut off.
    private int toolWork;

    /// What came, or what to say when nothing did. Neither when it was stopped.
    private async Task<(T? Its, string Problem)> GotAsync<T>(Func<CancellationToken, Task<T>> work, string failed, CancellationToken cancel = default)
    {
        toolWork++;
        try
        {
            using var end = CancellationTokenSource.CreateLinkedTokenSource(cancel, quitting.Token);
            return (await Task.Run(() => work(end.Token), end.Token), "");
        }
        catch (OperationCanceledException) { return (default, ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { return (default, Problem.Describe(e, failed)); }
        finally { toolWork--; }
    }

    public Task<(IReadOnlyList<SkillPlace>? Its, string Problem)> FindSkillsAsync(string words, CancellationToken cancel) => GotAsync(end => backend.FindSkillsAsync(words, end), Phrase.Of("GitHub couldn’t be asked."), cancel);
    public Task<(SkillList? Its, string Problem)> ListSkillsAsync(string address, CancellationToken cancel) => GotAsync(end => backend.ListSkillsAsync(address, end), Phrase.Of("GitHub couldn’t be asked."), cancel);
    public Task<(IReadOnlyList<SkillContent>? Its, string Problem)> DownloadSkillAsync(FoundSkill its, CancellationToken cancel) => GotAsync(end => backend.DownloadSkillAsync(its, end), Phrase.Of("The skill couldn’t be downloaded."), cancel);

    public async Task<(string Answer, bool Worked)> AddSkillAsync(AccountRow to, FoundSkill its, IReadOnlyList<SkillContent> files)
    {
        var problem = await TryAsync(() => { RefuseWhileErasing(to.Account); backend.AddSkill(to.Account, its, files); }, Phrase.Of("It couldn’t be added."));
        return (problem ?? Phrase.Of($"{to.FullName} has it now: {its.Name}. It counts from the next session."), problem is null);
    }

    public Task<(SkillUpdate? Its, string Problem)> LookForSkillAsync(AccountRow row, Tool tool) => GotAsync(end => backend.LookForSkillAsync(row.Account, tool, end), Phrase.Of("GitHub couldn’t be asked."));
    public Task<string?> UpdateSkillAsync(AccountRow row, Tool tool, SkillUpdate update) => TryAsync(() => { RefuseWhileErasing(row.Account); backend.UpdateSkill(row.Account, tool, update); }, Phrase.Of("It couldn’t be updated."));

    public async Task<string> UpdatePluginAsync(AccountRow row, Tool tool)
    {
        var (said, problem) = await GotAsync(end => { RefuseWhileErasing(row.Account); return backend.UpdatePluginAsync(row.Account, tool, end); }, Phrase.Of("It couldn’t be updated."));
        if (said is null) return problem;
        var done = Phrase.Of("Done. What is new counts from the next session.");
        return HiddenNames.Said(said, "") is { Length: > 0 } words ? done + " " + Phrase.Of($"The app said: {words}") : done;
    }

    public async Task<(string Text, IReadOnlyList<string> LeftOut, string Problem)> CombinedAsync(IReadOnlyList<Tool> parts)
    {
        try { var (text, left) = await Task.Run(() => backend.CombinedText(parts)); return (text, left, ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { return ("", [], Problem.Describe(e, Phrase.Of("The commands couldn’t be read."))); }
    }
    public async Task<(string Answer, bool Worked)> CombineAsync(AccountRow to, IReadOnlyList<Tool> parts, string name, string what)
    {
        var problem = await TryAsync(() => { RefuseWhileErasing(to.Account); backend.CombineTools(to.Account, parts, name, what); }, Phrase.Of("It couldn’t be added."));
        return (problem ?? Phrase.Of($"{to.FullName} has it now: {HiddenNames.Own(name.Trim())}. It counts from the next session."), problem is null);
    }

    public async Task<(IReadOnlyList<ToolSet> Sets, string Problem)> ToolSetsAsync()
    {
        try
        {
            var (sets, unread) = await Task.Run(backend.ToolSets);
            return (sets, unread == 0 ? "" : Phrase.Count(unread, $"1 set can’t be read. It stays where it is.", $"{Numbers.Count(unread):count} sets can’t be read. They stay where they are."));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return ([], Problem.Describe(e, Phrase.Of("The sets couldn’t be read."))); }
    }

    public async Task<(string Answer, bool Worked)> KeepToolSetAsync(AccountRow from, string name, IReadOnlyList<Tool> tools)
    {
        try
        {
            var its = await Task.Run(() => backend.KeepToolSet(from.Account, name, tools));
            var saved = Phrase.Of($"“{HiddenNames.Own(its.Name)}” is saved.");
            return (its.LeftOut.Count == 0 ? saved : saved + " " + Phrase.Of($"Left out, as they may have a key in them: {HiddenNames.Own(string.Join(Phrase.Comma, its.LeftOut))}"), true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return (Problem.Describe(e, Phrase.Of("The set couldn’t be saved.")), false); }
    }

    public async Task<string> GiveToolSetAsync(ToolSet its, AccountRow to)
    {
        try
        {
            RefuseWhileErasing(to.Account);
            var given = await Task.Run(() => backend.GiveToolSet(its, to.Account));
            static string Names(IReadOnlyList<string> all) => HiddenNames.Own(string.Join(Phrase.Comma, all));
            string[] lines =
            [
                given.Given.Count > 0 ? Phrase.Of($"{to.FullName} has it now: {Names(given.Given)}. It counts from the next session.") : Phrase.Of($"{to.FullName} got nothing new."),
                given.Had.Count > 0 ? Phrase.Of($"It had these names already: {Names(given.Had)}") : "",
                given.NotFor.Count > 0 ? Phrase.Of($"Its app can’t get these from OmniGraft: {Names(given.NotFor)}") : "",
                .. given.Wrong.Select(w => HiddenNames.Said(w, Phrase.Of("Something couldn’t be given to it."))),
            ];
            return string.Join("\n", lines.Where(l => l.Length > 0));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The set couldn’t be given to it.")); }
    }

    public Task<string?> DropToolSetAsync(ToolSet its) => TryAsync(() => backend.DropToolSet(its), Phrase.Of("The set couldn’t be deleted."));
}
