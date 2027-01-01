using System.Text;
using OmniGraft.Core;

namespace OmniGraft.App;

/// Skills, sets and updates for the demo. Nothing is asked or written.
internal partial class DemoBackend
{
    private List<ToolSet>? toolSets;
    private static SkillContent Demo(string name, string text, bool mayRun = false) => new(new(name, new('0', 40), text.Length, mayRun), Encoding.UTF8.GetBytes(text));
    private static readonly SkillContent[] DemoSkill =
    [
        Demo("SKILL.md", "---\nname: release-notes\ndescription: Writes the notes for a release from the merged changes\n---\n\n1. Run scripts/changes.py to list what was merged.\n2. Put the changes into groups.\n3. Write one short line for each.\n"),
        Demo("examples/notes.md", "# 2.1\n\n- Faster search\n- Dark colours\n"),
        Demo("scripts/changes.py", "import subprocess\n\nprint(subprocess.check_output([\"git\", \"log\", \"--merges\", \"--oneline\"], text=True))\n", mayRun: true),
    ];

    public Task<IReadOnlyList<SkillPlace>> FindSkillsAsync(string words, CancellationToken cancel) => Task.FromResult<IReadOnlyList<SkillPlace>>([new("example/skills", "Skills for releases, tests and documents", 1_840), new("example/office", "Works with tables and letters", 212)]);
    public Task<SkillList> ListSkillsAsync(string address, CancellationToken cancel)
    {
        var from = new SkillRepository("example", "skills", "HEAD", new('0', 40));
        IReadOnlyList<SkillFile> files = [.. DemoSkill.Select(f => f.File)];
        return Task.FromResult(new SkillList(from, [new(from, "skills/letters", "letters", [files[0]], null), new(from, "skills/release-notes", "release-notes", files, null), new(from, "skills/shared", "shared", [files[0]], Phrase.Of("It has a link to something else in it, which OmniGraft doesn’t follow."))]));
    }
    public Task<IReadOnlyList<SkillContent>> DownloadSkillAsync(FoundSkill its, CancellationToken cancel) => Task.FromResult<IReadOnlyList<SkillContent>>([.. DemoSkill.Take(its.Files.Count)]);
    public string AddSkill(Account to, FoundSkill its, IReadOnlyList<SkillContent> files) { lock (gate) DemoTools(to).Add(new(ToolKind.Skill, its.Name, "", "") { IsOn = true, From = its.From.Label }); return its.Name; }
    public Task<SkillUpdate?> LookForSkillAsync(Account account, Tool tool, CancellationToken cancel)
    {
        var old = DemoSkill[0].Bytes;
        return Task.FromResult<SkillUpdate?>(new(new(tool.Path, "example", "skills", "skills/release-notes", "HEAD", new('1', 40), new Dictionary<string, string>()),
        [
            new("SKILL.md", SkillChangeKind.Changed, false, old, Encoding.UTF8.GetBytes(DemoSkill[0].Text + "4. Put the number of the change behind it.\n")),
            new("examples/notes.md", SkillChangeKind.Kept, false, DemoSkill[1].Bytes, Encoding.UTF8.GetBytes("# 2.2\n\n- Faster search (12)\n")),
            new("scripts/numbers.py", SkillChangeKind.New, true, null, "print(1)\n"u8.ToArray()),
        ]));
    }
    public void UpdateSkill(Account account, Tool tool, SkillUpdate update) { }
    public Task<string> UpdatePluginAsync(Account account, Tool tool, CancellationToken cancel) => Task.FromResult("");
    public (string Text, IReadOnlyList<string> LeftOut) CombinedText(IReadOnlyList<Tool> parts) => (string.Join("\n\n", parts.Select((p, i) => $"## {i + 1}. {p.Name}\n\n{p.What}")), parts.Count > 0 ? ["allowed-tools"] : []);
    public Tool CombineTools(Account to, IReadOnlyList<Tool> parts, string name, string what) { var its = new Tool(ToolKind.Command, name, what, ""); lock (gate) DemoTools(to).Add(its); return its; }

    private List<ToolSet> DemoSets => toolSets ??= [new("", "Releases", Provider.Claude, [new(ToolKind.Server, "docs", "https://docs.example.com"), new(ToolKind.Skill, "release-notes", ""), new(ToolKind.Command, "check-change", ""), new(ToolKind.Command, "write-tests", "")], ["github"])];
    public (IReadOnlyList<ToolSet> Sets, int Unread) ToolSets() { lock (gate) return ([.. DemoSets], 0); }
    public ToolSet KeepToolSet(Account from, string name, IReadOnlyList<Tool> its)
    {
        var set = new ToolSet("", name, from.Provider, [.. its.Where(t => !t.MayHoldKeys).Select(t => new ToolSetPart(t.Kind, t.Name, t.What))], [.. its.Where(t => t.MayHoldKeys).Select(t => t.Name)]);
        lock (gate) DemoSets.Add(set);
        return set;
    }
    public ToolSetGiven GiveToolSet(ToolSet its, Account to)
    {
        lock (gate)
        {
            var had = its.Parts.Where(p => DemoTools(to).Any(t => t.Kind == p.Kind && t.Name == p.Name)).ToList();
            var next = its.Parts.Except(had).ToList();
            DemoTools(to).AddRange(next.Select(p => new Tool(p.Kind, p.Name, p.What, "")));
            return new([.. next.Select(p => p.Name)], [.. had.Select(p => p.Name)], [], []);
        }
    }
    public void DropToolSet(ToolSet its) { lock (gate) DemoSets.Remove(its); }
}
