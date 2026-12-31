using OmniGraft.Core;

namespace OmniGraft.App;

/// The settings of Claude Code and Codex. What changes something hands back what is wrong, or null.
internal sealed partial class MainModel
{
    public Task<CodeSettingsRead> ReadCodeSettingsAsync(AccountRow row, string? project) => Task.Run(() => backend.ReadCodeSettings(row.Account, project));
    public Task<string?> SaveCodeSettingsAsync(AccountRow row, IReadOnlyDictionary<string, string> changed, PermissionRules? rules) => TryAsync(() =>
    {
        RefuseWhileErasing(row.Account);
        backend.SaveCodeSettings(row.Account, changed, rules);
    }, Phrase.Of("The settings couldn’t be saved."));

    public Task<IReadOnlyList<SettingSet>> SettingSetsAsync(Provider app) => Task.Run(() => backend.SettingSets().Of(app));
    public Task<string?> KeepSettingSetAsync(SettingSet its) => TryAsync(() => backend.ChangeSettingSets(b => b.With(its)), Phrase.Of("The set couldn’t be saved."));
    public Task<string?> DropSettingSetAsync(SettingSet its) => TryAsync(() => backend.ChangeSettingSets(b => b.Without(its)), Phrase.Of("The set couldn’t be deleted."));
    public Task<string?> OpenCodeSettingsAsync(string file) => TryAsync(() => backend.EditTool(new Tool(ToolKind.Instructions, "", "", file)), Phrase.Of("The file couldn’t be opened."));
}
