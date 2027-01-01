using OmniGraft.Core;

namespace OmniGraft.App;

/// Asking an assistant about a tool, and the files of assistants that have no account here.
internal sealed partial class MainModel
{
    /// The accounts whose assistant can be asked, and what to say when there is none.
    public async Task<(IReadOnlyList<AccountRow> Rows, string Why)> RowsThatHelpAsync()
    {
        var rows = AllRows.Where(r => ToolHelp.Can(r.Account)).ToList();
        var apps = rows.Select(r => r.Provider).Distinct().ToList();
        HashSet<Provider> can;
        try { can = await Task.Run(() => apps.Where(a => backend.WhyNoHelp(a) is null).ToHashSet()); }
        catch (Exception e) when (e is not OutOfMemoryException) { return ([], Problem.Describe(e, Phrase.Of("The accounts couldn’t be looked through."))); }
        rows.RemoveAll(r => !can.Contains(r.Provider));
        return (rows, rows.Count > 0 ? "" : Phrase.Of("No account can be asked now. It needs the command of Claude Code, Codex, Antigravity CLI or Grok Build on this PC, and an account of it."));
    }

    /// What is wrong, or null.
    public async Task<string?> AskAssistantAsync(AccountRow row, string prompt)
    {
        try { RefuseWhileErasing(row.Account); await Task.Run(() => backend.AskAssistant(row.Account, prompt)); return null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The terminal couldn’t be opened.")); }
    }

    /// Without them only their line is missing.
    public async Task<IReadOnlyList<OtherAssistant>> OtherAssistantsAsync()
    {
        try { return await Task.Run(backend.OtherAssistantsHere); }
        catch (Exception e) when (e is not OutOfMemoryException) { return []; }
    }

    public Task<IReadOnlyList<AssistantFolder>> AssistantFoldersAsync() => Task.Run(backend.AssistantFolders);
    public Task<(AssistantText Text, string? Earlier)> ReadAssistantFileAsync(AssistantFile file) => Task.Run(() => (backend.ReadAssistantFile(file), EarlierOf(file)));
    public Task<(AssistantText Text, string? Earlier)> SaveAssistantFileAsync(AssistantFile file, string text, string was) => Task.Run(() => (backend.SaveAssistantFile(file, text, was), EarlierOf(file)));

    /// It is only a way back, and its loss no reason to hide the file.
    private string? EarlierOf(AssistantFile file)
    {
        try { return backend.EarlierAssistantText(file); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }
}
