using OmniGraft.Core;

namespace OmniGraft.App;

/// Skills from the internet, updates, commands that are put together, and sets.
internal sealed partial class ToolsModel
{
    public MainModel Main => main;

    /// Hands back what is newer, to be shown before anything changes.
    public async Task<SkillUpdate?> LookAsync(ToolPlace place)
    {
        if (IsBusy) return null;
        (IsBusy, place.Answer) = (true, Phrase.Of("Asking GitHub…"));
        var (its, problem) = await main.LookForSkillAsync(place.Row, place.Tool);
        place.Answer = its is not null ? "" : problem.Length > 0 ? problem : Phrase.Of("There is no newer version.");
        IsBusy = false;
        return its;
    }

    public async Task<(string Answer, bool Worked)> UpdateSkillAsync(ToolPlace place, SkillUpdate update)
    {
        if (await main.UpdateSkillAsync(place.Row, place.Tool, update) is { } problem) return (problem, false);
        var answer = Phrase.Of("Updated. It counts from the next session, and the version before is in the Recycle Bin.");
        await ReadAsync();
        Say(place, answer);
        return (answer, true);
    }

    public async Task UpdatePluginAsync(ToolPlace place)
    {
        if (IsBusy) return;
        (IsBusy, place.Answer) = (true, Phrase.Of("Updating it. This can take a minute."));
        var answer = await main.UpdatePluginAsync(place.Row, place.Tool);
        await ReadAsync();
        IsBusy = false;
        Say(place, answer);
    }

    /// The list was made anew, and somebody may have chosen another line meanwhile.
    private void Say(ToolPlace place, string answer)
    {
        if (Rows.SelectMany(r => r.Places).FirstOrDefault(p => p.Row == place.Row && p.Tool.Kind == place.Tool.Kind && p.Tool.Name == place.Tool.Name && p.Tool.Path == place.Tool.Path) is { } now) now.Answer = answer;
    }

    public async Task<(string Answer, bool Worked)> AddSkillAsync(AccountRow to, FoundSkill its, IReadOnlyList<SkillContent> files) => await ReadAfter(await main.AddSkillAsync(to, its, files));
    public async Task<(string Answer, bool Worked)> CombineAsync(AccountRow to, IReadOnlyList<Tool> parts, string name, string what) => await ReadAfter(await main.CombineAsync(to, parts, name, what));
    private async Task<(string Answer, bool Worked)> ReadAfter((string Answer, bool Worked) its) { if (its.Worked) await ReadAsync(); return its; }

    /// All commands of the same app, also those of its other accounts.
    public IReadOnlyList<PromptPart> PartsFor(AccountRow to) => [.. found.Where(f => f.Row.Provider == to.Provider).OrderBy(f => f.Row != to).SelectMany(f => f.List.Tools.Where(t => t.Kind == ToolKind.Command).Select(t => new PromptPart(t, f.Row)))];
    /// Accounts that can get a command that is made from others.
    public IReadOnlyList<AccountRow> Combiners => [.. Receivers(ToolKind.Command).Where(r => PartsFor(r).Count > 1)];

    public IReadOnlyList<Tool> Keepable(AccountRow from) => [.. ToolsOf(from).Where(ToolShelf.CanKeep)];
    public IReadOnlyList<AccountRow> Keepers => [.. found.Where(f => Keepable(f.Row).Count > 0).Select(f => f.Row)];
    public async Task<string> GiveAsync(ToolSet its, AccountRow to) { var answer = await main.GiveToolSetAsync(its, to); await ReadAsync(); return answer; }
}
