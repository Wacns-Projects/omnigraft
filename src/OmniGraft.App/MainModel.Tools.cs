using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What the assistants of the accounts work with. Each hands back what came of it, for beside the button.
internal sealed partial class MainModel
{
    public async Task<IReadOnlyList<(AccountRow Row, ToolList List)>> ReadToolsAsync()
    {
        var rows = AllRows.Where(r => ToolShelf.CanRead(r.Account)).Select(r => (Row: r, r.Account)).ToList();
        return await Task.Run(() => rows.Select(r => (r.Row, backend.ToolsOf(r.Account))).ToList());
    }

    public async Task<string> SwitchToolAsync(AccountRow row, Tool tool, bool on)
    {
        try
        {
            RefuseWhileErasing(row.Account);
            await Task.Run(() => backend.SwitchTool(row.Account, tool, on));
            return on ? Phrase.Of("Switched on. It counts from the next session.") : Phrase.Of("Switched off. It counts from the next session.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("It couldn’t be switched.")); }
    }

    /// With it comes what puts it back, when something can.
    public async Task<(string Answer, bool Worked, Func<Task<(string Answer, bool Worked)>>? Back)> RemoveToolAsync(AccountRow row, Tool tool)
    {
        try
        {
            RefuseWhileErasing(row.Account);
            // Of one that only leads to a folder, that folder stays and nothing is in the bin.
            var wasLink = new DirectoryInfo(tool.Path).LinkTarget is not null;
            var back = await Task.Run(() => backend.RemoveTool(row.Account, tool));
            var name = HiddenNames.Own(tool.Name);
            return (back is null && !wasLink ? Phrase.Of($"“{name}” of {row.FullName} is in the Recycle Bin.") : Phrase.Of($"“{name}” was removed from {row.FullName}."), true, back is null ? null : async () =>
            {
                try { RefuseWhileErasing(row.Account); await Task.Run(back); return (Phrase.Of($"“{name}” is back."), true); }
                catch (Exception e) when (e is not OutOfMemoryException) { return (Problem.Describe(e, Phrase.Of("It couldn’t be put back.")), false); }
            });
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return (Problem.Describe(e, Phrase.Of("It couldn’t be removed.")), false, null); }
    }

    /// One after another, so that one that doesn't fit leaves out only itself.
    public async Task<string> CopyToolsAsync(IReadOnlyList<Tool> tools, AccountRow from, AccountRow to)
    {
        var (done, wrong) = (0, new List<string>());
        foreach (var tool in tools)
        {
            try
            {
                RefuseWhileErasing(to.Account);
                await Task.Run(() => backend.CopyTool(tool, from.Account, to.Account));
                done++;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { wrong.Add($"{HiddenNames.Own(tool.Name)}: {Problem.Describe(e, Phrase.Of("It couldn’t be copied."))}"); }
        }
        if (done > 0) wrong.Insert(0, Phrase.Count(done, $"1 thing was copied to {to.FullName}. It counts from the next session.", $"{Numbers.Count(done):count} things were copied to {to.FullName}. They count from the next session."));
        return string.Join("\n", wrong);
    }

    public async Task<string> TestToolAsync(AccountRow row, Tool tool)
    {
        try
        {
            var its = await Task.Run(() => backend.TestToolAsync(row.Account, tool));
            // Some offer dozens.
            var names = string.Join(Phrase.Comma, its.Offers.Take(8)) + (its.Offers.Count > 8 ? "…" : "");
            return its.Offers.Count == 0 ? Phrase.Of("It works and answered.") : Phrase.Count(its.Offers.Count, $"It works and offers 1 tool: {names}", $"It works and offers {Numbers.Count(its.Offers.Count):count} tools: {names}");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("It couldn’t be tested.")); }
    }

    /// Hands back what to say, and whether it worked.
    public async Task<(string Answer, bool Worked)> AddToolAsync(AccountRow to, ToolKind kind, string name, string text, string hands, string? folder)
    {
        try
        {
            RefuseWhileErasing(to.Account);
            if (kind == ToolKind.Server) return (Added(await Task.Run(() => backend.AddServers(to.Account, text, name, hands))), true);
            if (folder is not null) return (Added([await Task.Run(() => backend.AddSkill(to.Account, folder))]), true);
            var made = await Task.Run(() => backend.MakeTool(to.Account, kind, name, text));
            await Task.Run(() => backend.EditTool(made));
            return (Phrase.Of($"“{made.Name}” of {to.FullName} is open in Notepad. Write there what the assistant should do, and save it."), true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return (Problem.Describe(e, Phrase.Of("It couldn’t be added.")), false); }
        string Added(IReadOnlyList<string> names) => Phrase.Of($"{to.FullName} has it now: {string.Join(Phrase.Comma, names)}. It counts from the next session.");
    }

    public async Task<(string Answer, bool Worked)> AddHookAsync(AccountRow to, string when, string tools, string command)
    {
        try
        {
            RefuseWhileErasing(to.Account);
            await Task.Run(() => backend.AddHook(to.Account, when, tools, command));
            // Codex passes over a new one until then.
            return (to.Provider == Provider.ChatGpt ? Phrase.Of($"{to.FullName} has it now. Codex runs it only once you have trusted it: type /hooks in its next session.") : Phrase.Of($"{to.FullName} has it now. It counts from the next session."), true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return (Problem.Describe(e, Phrase.Of("It couldn’t be added.")), false); }
    }

    /// Null when it worked, as the other window shows it then.
    public async Task<string?> OpenToolAsync(Tool tool, bool edits)
    {
        try { await Task.Run(() => { if (edits) backend.EditTool(tool); else backend.ShowTool(tool); }); return null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("It couldn’t be opened.")); }
    }
}
