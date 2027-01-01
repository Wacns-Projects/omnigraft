using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    /// By the name of the account.
    public Dictionary<string, List<Tool>> Tools { get; } = [];
    public Exception? ToolProblem { get; set; }
    public List<string> ToolsOpened { get; } = [];
    private List<Tool> Of(Account account) => Tools.TryGetValue(account.Name, out var its) ? its : Tools[account.Name] = [];

    public ToolList ToolsOf(Account account) { lock (Tools) return new([.. Of(account)], []); }
    public void SwitchTool(Account account, Tool tool, bool on) { if (ToolProblem is { } e) throw e; lock (Tools) { var its = Of(account); its[its.IndexOf(tool)] = tool with { IsOn = on }; } }
    public Action? RemoveTool(Account account, Tool tool) { if (ToolProblem is { } e) throw e; lock (Tools) Of(account).Remove(tool); return tool.Kind == ToolKind.Skill ? null : () => { if (ToolProblem is { } its) throw its; lock (Tools) Of(account).Add(tool); }; }
    public void CopyTool(Tool tool, Account from, Account to) { if (ToolProblem is { } e) throw e; lock (Tools) Of(to).Add(tool); }
    public IReadOnlyList<string> AddServers(Account to, string text, string name, string hands) { if (ToolProblem is { } e) throw e; lock (Tools) Of(to).Add(new(ToolKind.Server, name, text, "")); return [name]; }
    public string AddSkill(Account to, string folder) { if (ToolProblem is { } e) throw e; lock (Tools) Of(to).Add(new(ToolKind.Skill, "added", "", folder)); return "added"; }
    public Tool MakeTool(Account to, ToolKind kind, string name, string what) { if (ToolProblem is { } e) throw e; var its = new Tool(kind, name, what, @"C:\nowhere\" + name); lock (Tools) Of(to).Add(its); return its; }
    public void AddHook(Account to, string when, string tools, string command) { if (ToolProblem is { } e) throw e; lock (Tools) Of(to).Add(new(ToolKind.Hook, when, command, tools) { Key = command }); }
    public Task<ToolAnswer> TestToolAsync(Account account, Tool tool) => ToolProblem is { } e ? Task.FromException<ToolAnswer>(e) : Task.FromResult(new ToolAnswer(tool.Name, ["one", "two"]));
    public IReadOnlyList<SkillPlace> SkillPlaces { get; set; } = [];
    public SkillList? SkillsThere { get; set; }
    public IReadOnlyList<SkillContent> SkillFiles { get; set; } = [];
    public SkillUpdate? NewerSkill { get; set; }
    public TaskCompletionSource<string>? PluginRuns { get; set; }
    public List<string> SkillsAsked { get; } = [];
    public List<ToolSet> SetsKept { get; } = [];
    private Task<T> Asked<T>(string what, T its) { lock (SkillsAsked) SkillsAsked.Add(what); return ToolProblem is { } e ? Task.FromException<T>(e) : Task.FromResult(its); }
    public Task<IReadOnlyList<SkillPlace>> FindSkillsAsync(string words, CancellationToken cancel) => Asked("find " + words, SkillPlaces);
    public Task<SkillList> ListSkillsAsync(string address, CancellationToken cancel) => Asked("list " + address, SkillsThere!);
    public Task<IReadOnlyList<SkillContent>> DownloadSkillAsync(FoundSkill its, CancellationToken cancel) => Asked("download " + its.Name, SkillFiles);
    public string AddSkill(Account to, FoundSkill its, IReadOnlyList<SkillContent> files) { if (ToolProblem is { } e) throw e; lock (Tools) Of(to).Add(new(ToolKind.Skill, its.Name, "", "") { From = its.From.Label }); return its.Name; }
    public Task<SkillUpdate?> LookForSkillAsync(Account account, Tool tool, CancellationToken cancel) => Asked("look " + tool.Name, NewerSkill);
    public void UpdateSkill(Account account, Tool tool, SkillUpdate update) { if (ToolProblem is { } e) throw e; lock (SkillsAsked) SkillsAsked.Add("update " + tool.Name); }
    public Task<string> UpdatePluginAsync(Account account, Tool tool, CancellationToken cancel) => PluginRuns?.Task ?? Asked("plugin " + tool.Name, "up to date");
    public (string Text, IReadOnlyList<string> LeftOut) CombinedText(IReadOnlyList<Tool> parts) { if (ToolProblem is { } e) throw e; return (string.Join(" + ", parts.Select(p => p.Name)), ["model"]); }
    public Tool CombineTools(Account to, IReadOnlyList<Tool> parts, string name, string what) { if (ToolProblem is { } e) throw e; var its = new Tool(ToolKind.Command, name, string.Join(" + ", parts.Select(p => p.Name)), ""); lock (Tools) Of(to).Add(its); return its; }
    public (IReadOnlyList<ToolSet> Sets, int Unread) ToolSets() { lock (SetsKept) return ([.. SetsKept], 0); }
    public ToolSet KeepToolSet(Account from, string name, IReadOnlyList<Tool> its) { if (ToolProblem is { } e) throw e; var set = new ToolSet("", name, from.Provider, [.. its.Where(t => !t.MayHoldKeys).Select(t => new ToolSetPart(t.Kind, t.Name, t.What))], [.. its.Where(t => t.MayHoldKeys).Select(t => t.Name)]); lock (SetsKept) SetsKept.Add(set); return set; }
    public ToolSetGiven GiveToolSet(ToolSet its, Account to) { if (ToolProblem is { } e) throw e; lock (Tools) Of(to).AddRange(its.Parts.Select(p => new Tool(p.Kind, p.Name, p.What, ""))); return new([.. its.Parts.Select(p => p.Name)], ["old"], [], []); }
    public void DropToolSet(ToolSet its) { lock (SetsKept) SetsKept.Remove(its); }
    public void ShowTool(Tool tool) => ToolsOpened.Add("show " + tool.Name);
    public void EditTool(Tool tool) => ToolsOpened.Add("edit " + tool.Name);
}
