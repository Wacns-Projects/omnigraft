using OmniGraft.Core;

namespace OmniGraft.App;

/// An assistant that is asked about a tool, and the files of assistants that have no account here.
internal partial interface IBackend
{
    /// Why the command of this app can’t be asked, or null. Looks only whether it is there.
    string? WhyNoHelp(Provider app);
    /// Opens it in a terminal with this text, which it sends at once.
    void AskAssistant(Account account, string prompt);
    /// Those with a folder on this PC.
    IReadOnlyList<OtherAssistant> OtherAssistantsHere();
    IReadOnlyList<AssistantFolder> AssistantFolders();
    AssistantText ReadAssistantFile(AssistantFile file);
    /// Throws AssistantFileChangedException when the file isn’t the one that was read.
    AssistantText SaveAssistantFile(AssistantFile file, string text, string was);
    /// From before it was last saved here, or null.
    string? EarlierAssistantText(AssistantFile file);
}

internal sealed partial class LiveBackend
{
    public string? WhyNoHelp(Provider app)
    {
        try { _ = ToolHelp.ProgramOf(app); return null; }
        catch (GraftException e) { return e.Message; }
    }
    public void AskAssistant(Account account, string prompt) => Opener.AskAbout(account, prompt);
    private OtherAssistants Others => new(AssistantPlaces.OfThisPc(), System.IO.Path.Combine(store.Root, OtherAssistants.BackupName));
    public IReadOnlyList<OtherAssistant> OtherAssistantsHere() => Others.Found();
    public IReadOnlyList<AssistantFolder> AssistantFolders() => Others.Look();
    public AssistantText ReadAssistantFile(AssistantFile file) => Others.Read(file);
    public AssistantText SaveAssistantFile(AssistantFile file, string text, string was) => Others.Save(file, text, was);
    public string? EarlierAssistantText(AssistantFile file) => Others.Earlier(file);
}

internal partial class DemoBackend
{
    private const string ClawPlace = @"C:\Users\you\.openclaw\workspace", HermesPlace = @"C:\Users\you\AppData\Local\hermes";
    private readonly Dictionary<string, string> assistantTexts = new()
    {
        ["AGENTS.md"] = "# How you work\n\n- Answer in short sentences.\n- Ask before you send anything to somebody.\n- Write down what was decided in the notes of the day.\n",
        ["SOUL.md"] = "# Who you are\n\nCalm, friendly and exact. You say when you don’t know something.\n",
        ["MEMORY.md"] = "# What to keep in mind\n\n- The shop runs on the second server.\n- Releases go out on Tuesdays.\n",
        [@"memory\2027-01-01.md"] = "# 1 January\n\nLooked through the open invoices.\n",
        [@"skills\weekly-report\SKILL.md"] = "---\nname: weekly-report\ndescription: Writes the report for the week\n---\n\nCollect what was finished, then write five sentences.\n",
        [@"memories\MEMORY.md"] = "The project website uses pnpm, not npm.\n§\nTests run on GitHub and never on this PC.\n§\nThe backup drive is D:.",
        [@"memories\USER.md"] = "Prefers short answers.\n§\nWorks from nine to five.",
    };
    private readonly Dictionary<string, string> earlierTexts = [];

    public string? WhyNoHelp(Provider app) => null;
    public void AskAssistant(Account account, string prompt) => OpenTerminal(account);
    public IReadOnlyList<OtherAssistant> OtherAssistantsHere() => [OtherAssistant.OpenClaw, OtherAssistant.Hermes];
    public IReadOnlyList<AssistantFolder> AssistantFolders() =>
    [
        new(OtherAssistant.OpenClaw, [new(OtherAssistant.OpenClaw, AssistantFileKind.Work, "AGENTS.md", ClawPlace), new(OtherAssistant.OpenClaw, AssistantFileKind.Character, "SOUL.md", ClawPlace), new(OtherAssistant.OpenClaw, AssistantFileKind.Memory, "MEMORY.md", ClawPlace),
            new(OtherAssistant.OpenClaw, AssistantFileKind.Day, @"memory\2027-01-01.md", ClawPlace), new(OtherAssistant.OpenClaw, AssistantFileKind.Skill, @"skills\weekly-report\SKILL.md", ClawPlace)]),
        new(OtherAssistant.Hermes, [new(OtherAssistant.Hermes, AssistantFileKind.Memory, @"memories\MEMORY.md", HermesPlace), new(OtherAssistant.Hermes, AssistantFileKind.Person, @"memories\USER.md", HermesPlace)]),
    ];
    public AssistantText ReadAssistantFile(AssistantFile file) { lock (gate) return new(assistantTexts[file.Name], assistantTexts[file.Name]); }
    public AssistantText SaveAssistantFile(AssistantFile file, string text, string was)
    {
        lock (gate)
        {
            var now = assistantTexts[file.Name];
            if (now != was) throw new AssistantFileChangedException(new(now, now));
            (earlierTexts[file.Name], assistantTexts[file.Name]) = (now, text);
            return new(text, text);
        }
    }
    public string? EarlierAssistantText(AssistantFile file) { lock (gate) return earlierTexts.GetValueOrDefault(file.Name); }
}
