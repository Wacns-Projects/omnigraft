using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public HashSet<Provider> NoHelp { get; } = [];
    public List<(string Name, string Prompt)> AskedAbout { get; } = [];
    public IReadOnlyList<AssistantFolder> OthersHere { get; set; } = [];
    public Dictionary<string, string> AssistantTexts { get; } = [];
    public Dictionary<string, string> AssistantTextsBefore { get; } = [];
    public Exception? AssistantProblem { get; set; }

    public string? WhyNoHelp(Provider app) => NoHelp.Contains(app) ? "It isn’t here." : null;
    public void AskAssistant(Account account, string prompt) { if (TerminalProblem is { } e) throw e; AskedAbout.Add((account.Name, prompt)); }
    public IReadOnlyList<OtherAssistant> OtherAssistantsHere() => [.. OthersHere.Select(f => f.Of)];
    public IReadOnlyList<AssistantFolder> AssistantFolders() => OthersHere;
    public AssistantText ReadAssistantFile(AssistantFile file) => AssistantProblem is { } e ? throw e : new(AssistantTexts[file.Name], AssistantTexts[file.Name]);
    public AssistantText SaveAssistantFile(AssistantFile file, string text, string was)
    {
        if (AssistantProblem is { } e) throw e;
        var now = AssistantTexts[file.Name];
        if (now != was) throw new AssistantFileChangedException(new(now, now));
        (AssistantTextsBefore[file.Name], AssistantTexts[file.Name]) = (now, text);
        return new(text, text);
    }
    public string? EarlierAssistantText(AssistantFile file) => AssistantTextsBefore.GetValueOrDefault(file.Name);
}
