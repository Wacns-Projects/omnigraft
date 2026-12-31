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
    public void ShowTool(Tool tool) => ToolsOpened.Add("show " + tool.Name);
    public void EditTool(Tool tool) => ToolsOpened.Add("edit " + tool.Name);
}
