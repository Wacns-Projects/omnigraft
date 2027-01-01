using System.Diagnostics;
using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// Connected tools, skills and the rest of what the assistants of the accounts work with.
internal partial interface IBackend
{
    ToolList ToolsOf(Account account);
    void SwitchTool(Account account, Tool tool, bool on);
    /// Hands back what puts it back, or null when it is in the Recycle Bin.
    Action? RemoveTool(Account account, Tool tool);
    void CopyTool(Tool tool, Account from, Account to);
    IReadOnlyList<string> AddServers(Account to, string text, string name, string hands);
    string AddSkill(Account to, string folder);
    Tool MakeTool(Account to, ToolKind kind, string name, string what);
    void AddHook(Account to, string when, string tools, string command);
    Task<ToolAnswer> TestToolAsync(Account account, Tool tool);
    Task<IReadOnlyList<SkillPlace>> FindSkillsAsync(string words, CancellationToken cancel);
    Task<SkillList> ListSkillsAsync(string address, CancellationToken cancel);
    Task<IReadOnlyList<SkillContent>> DownloadSkillAsync(FoundSkill its, CancellationToken cancel);
    string AddSkill(Account to, FoundSkill its, IReadOnlyList<SkillContent> files);
    /// Null when there is none.
    Task<SkillUpdate?> LookForSkillAsync(Account account, Tool tool, CancellationToken cancel);
    void UpdateSkill(Account account, Tool tool, SkillUpdate update);
    /// Hands back what the app's command said.
    Task<string> UpdatePluginAsync(Account account, Tool tool, CancellationToken cancel);
    /// With the names of what isn't carried over.
    (string Text, IReadOnlyList<string> LeftOut) CombinedText(IReadOnlyList<Tool> parts);
    Tool CombineTools(Account to, IReadOnlyList<Tool> parts, string name, string what);
    (IReadOnlyList<ToolSet> Sets, int Unread) ToolSets();
    ToolSet KeepToolSet(Account from, string name, IReadOnlyList<Tool> its);
    ToolSetGiven GiveToolSet(ToolSet its, Account to);
    void DropToolSet(ToolSet its);
    /// In Explorer.
    void ShowTool(Tool tool);
    /// In Windows' own editor for texts.
    void EditTool(Tool tool);
}

internal sealed partial class LiveBackend
{
    private ToolShelf Shelf => new() { Borrows = account => SetupOf(account)?.Parts ?? SetupParts.None, Origins = new(store.Root) };
    public ToolList ToolsOf(Account account) => Shelf.Of(account);
    public void SwitchTool(Account account, Tool tool, bool on) => Shelf.Switch(account, tool, on);
    public Action? RemoveTool(Account account, Tool tool) => Shelf.Remove(account, tool);
    public void CopyTool(Tool tool, Account from, Account to) => Shelf.Copy(tool, from, to);
    public IReadOnlyList<string> AddServers(Account to, string text, string name, string hands) => Shelf.AddServers(to, text, name, hands);
    public string AddSkill(Account to, string folder) => Shelf.AddSkill(to, folder);
    public Tool MakeTool(Account to, ToolKind kind, string name, string what) => Shelf.Make(to, kind, name, what);
    public void AddHook(Account to, string when, string tools, string command) => Shelf.AddHook(to, when, tools, command);
    public Task<ToolAnswer> TestToolAsync(Account account, Tool tool) => Shelf.TestAsync(account, tool);

    public Task<IReadOnlyList<SkillPlace>> FindSkillsAsync(string words, CancellationToken cancel) => SkillSource.FindAsync(words, cancel);
    public Task<SkillList> ListSkillsAsync(string address, CancellationToken cancel) => SkillSource.ListAsync(address, cancel);
    public Task<IReadOnlyList<SkillContent>> DownloadSkillAsync(FoundSkill its, CancellationToken cancel) => SkillSource.DownloadAsync(its, null, cancel);
    public string AddSkill(Account to, FoundSkill its, IReadOnlyList<SkillContent> files) => Shelf.AddSkill(to, its, files);
    public Task<SkillUpdate?> LookForSkillAsync(Account account, Tool tool, CancellationToken cancel) => Shelf.LookForNewerAsync(account, tool, cancel);
    public void UpdateSkill(Account account, Tool tool, SkillUpdate update) => Shelf.UpdateSkill(account, tool, update);
    public Task<string> UpdatePluginAsync(Account account, Tool tool, CancellationToken cancel) => PluginUpdate.RunAsync(account, tool, new AccountStarts(store.Root), cancel);
    public (string Text, IReadOnlyList<string> LeftOut) CombinedText(IReadOnlyList<Tool> parts) => (ToolShelf.Combined(parts), ToolShelf.LeftOut(parts));
    public Tool CombineTools(Account to, IReadOnlyList<Tool> parts, string name, string what) => Shelf.Combine(to, parts, name, what);
    private ToolSets Sets => new(store.Root, Shelf);
    public (IReadOnlyList<ToolSet> Sets, int Unread) ToolSets() => Sets.Load();
    public ToolSet KeepToolSet(Account from, string name, IReadOnlyList<Tool> its) => Sets.Keep(from, name, its);
    public ToolSetGiven GiveToolSet(ToolSet its, Account to) => Sets.Give(its, to);
    public void DropToolSet(ToolSet its) => Sets.Drop(its);

    public void ShowTool(Tool tool)
    {
        if (!Path.Exists(tool.Path)) throw new GraftException(Phrase.Of("It isn’t there any more."));
        // Explorer has rules of its own for quotes.
        using var process = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{tool.Path}\""));
    }

    public void EditTool(Tool tool)
    {
        if (ToolShelf.TextOf(tool) is not { } file || !File.Exists(file)) throw new GraftException(Phrase.Of("It isn’t there any more."));
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { ArgumentList = { file } });
    }
}

internal partial class DemoBackend
{
    private readonly Dictionary<string, List<Tool>> tools = [];

    private List<Tool> DemoTools(Account account)
    {
        if (tools.TryGetValue(Id(account), out var made)) return made;
        var home = $@"C:\Users\you\{(account.IsDefault ? "" : $@".omnigraft\accounts\{account.Name}\")}.{Providers.Key(account.Provider)}";
        Tool Make(ToolKind kind, string name, string what, bool? on = null) => new(kind, name, what, Path.Combine(home, kind.ToString().ToLowerInvariant(), name)) { IsOn = on };
        bool? servers = account.Provider == Provider.Claude ? null : true;
        List<Tool> its = [Make(ToolKind.Server, "github", "https://api.githubcopilot.com", servers) with { Hands = ["Authorization"], MayHoldKeys = true }, Make(ToolKind.Skill, "release-notes", "Writes the notes for a release from the merged changes", true) with { From = account.Provider == Provider.Claude ? "example/skills" : "" }];
        if (account.IsDefault)
        {
            its.Add(Make(ToolKind.Server, "playwright", "npx", servers) with { MayHoldKeys = true });
            its.Add(Make(ToolKind.Skill, "pdf-forms", "Reads and fills in forms in PDF files", account.Provider != Provider.ChatGpt));
            its.Add(Make(ToolKind.Instructions, account.Provider == Provider.Claude ? "CLAUDE.md" : "AGENTS.md", "Answer in short sentences"));
        }
        if (account.Provider == Provider.Claude)
        {
            its.Add(Make(ToolKind.Command, "check-change", "Reads the change and names what could go wrong"));
            its.Add(Make(ToolKind.Command, "write-tests", "Writes the tests that are missing"));
            its.Add(Make(ToolKind.Agent, "reviewer", "Reads a change and looks for mistakes"));
            its.Add(Make(ToolKind.Plugin, "commit-commands", "claude-plugins-official", account.IsDefault));
            if (account.IsDefault) { its.Add(Make(ToolKind.Hook, "PostToolUse (Edit)", "prettier.cmd")); its.Add(Make(ToolKind.Memory, "C--Projects-website", "The shop runs on the second server")); }
        }
        return tools[Id(account)] = its;
    }

    public virtual ToolList ToolsOf(Account account) { lock (gate) return new([.. DemoTools(account).OrderBy(t => t.Kind).ThenBy(t => t.Name)], []); }
    public void SwitchTool(Account account, Tool tool, bool on) { lock (gate) { var its = DemoTools(account); its[its.FindIndex(t => t.Kind == tool.Kind && t.Name == tool.Name)] = tool with { IsOn = on }; } }
    public Action? RemoveTool(Account account, Tool tool)
    {
        lock (gate) DemoTools(account).RemoveAll(t => t.Kind == tool.Kind && t.Name == tool.Name);
        return tool.Kind == ToolKind.Skill ? null : () => { lock (gate) DemoTools(account).Add(tool); };
    }
    public void CopyTool(Tool tool, Account from, Account to) { lock (gate) DemoTools(to).Add(tool); }
    public IReadOnlyList<string> AddServers(Account to, string text, string name, string hands) { lock (gate) DemoTools(to).Add(new(ToolKind.Server, name, "", "") { MayHoldKeys = true }); return [name]; }
    public string AddSkill(Account to, string folder) { lock (gate) DemoTools(to).Add(new(ToolKind.Skill, Path.GetFileName(folder), "", folder) { IsOn = true }); return Path.GetFileName(folder); }
    public Tool MakeTool(Account to, ToolKind kind, string name, string what) { var its = new Tool(kind, name.Length == 0 ? "AGENTS.md" : name, what, ""); lock (gate) DemoTools(to).Add(its); return its; }
    public void AddHook(Account to, string when, string tools, string command) { lock (gate) DemoTools(to).Add(new(ToolKind.Hook, when, command.Split(' ')[0], "") { Key = command }); }
    public Task<ToolAnswer> TestToolAsync(Account account, Tool tool) => Task.FromResult(new ToolAnswer(tool.Name, ["search", "read", "write"]));
    public void ShowTool(Tool tool) { }
    public void EditTool(Tool tool) { }
}
