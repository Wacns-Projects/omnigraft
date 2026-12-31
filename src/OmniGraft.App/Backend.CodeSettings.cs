using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The settings files of Claude Code and Codex, and sets of them that the person saved.
internal partial interface IBackend
{
    CodeSettingsRead ReadCodeSettings(Account account, string? project);
    void SaveCodeSettings(Account account, IReadOnlyDictionary<string, string> changed, PermissionRules? rules);
    SettingSetBook SettingSets();
    SettingSetBook ChangeSettingSets(Func<SettingSetBook, SettingSetBook> change);
}

internal sealed partial class LiveBackend
{
    private SettingSets SavedSets { get; } = new(AccountStore.DefaultRoot);
    public CodeSettingsRead ReadCodeSettings(Account account, string? project) => new CodeSettings().Read(account, project);
    public void SaveCodeSettings(Account account, IReadOnlyDictionary<string, string> changed, PermissionRules? rules) => Shelf.SaveSettings(account, changed, rules);
    public SettingSetBook SettingSets() => SavedSets.Load();
    public SettingSetBook ChangeSettingSets(Func<SettingSetBook, SettingSetBook> change) => SavedSets.Change(change);
}

internal partial class DemoBackend
{
    private readonly Dictionary<string, (Dictionary<string, string> Values, PermissionRules Rules)> codeSettings = [];
    private SettingSetBook sets = new() { Sets = [new("Careful", "claude", new Dictionary<string, string> { ["permissions.defaultMode"] = "plan" }, new([], ["Bash(git push *)"], ["Read(**/.env)"]))] };

    private (Dictionary<string, string> Values, PermissionRules Rules) CodeSettingsOf(Account account)
    {
        if (codeSettings.TryGetValue(Id(account), out var its)) return its;
        var values = CodeSettings.All(account.Provider).ToDictionary(s => s.Key, _ => "");
        values["model"] = account.Provider == Provider.Claude ? "opus" : "";
        if (account.Provider == Provider.Claude) (values["effortLevel"], values["cleanupPeriodDays"]) = ("high", "90");
        return codeSettings[Id(account)] = (values, account.Provider == Provider.Claude ? new(["Bash(npm run *)"], ["Bash(git push *)"], ["Read(**/.env)"]) : PermissionRules.None);
    }

    public CodeSettingsRead ReadCodeSettings(Account account, string? project)
    {
        lock (gate)
        {
            var (values, rules) = CodeSettingsOf(account);
            var above = new Dictionary<string, SettingAbove>();
            if (project is not null && account.Provider == Provider.Claude) above["model"] = new("sonnet", Phrase.Of($"the project’s {@".claude\settings.json"}"));
            return new(Path.Combine(@"C:\Users\you", CodeSettings.FileOf(account) is var file ? Path.GetFileName(file) : ""), new Dictionary<string, string>(values), above, rules, [], ToolShelf.CanChange(account) && account.Provider == Provider.Claude ? null : Phrase.Of("The demo only shows these."));
        }
    }
    public void SaveCodeSettings(Account account, IReadOnlyDictionary<string, string> changed, PermissionRules? rules)
    {
        lock (gate)
        {
            var its = CodeSettingsOf(account);
            foreach (var (key, value) in changed) its.Values[key] = value;
            codeSettings[Id(account)] = (its.Values, rules ?? its.Rules);
        }
    }
    public SettingSetBook SettingSets() { lock (gate) return sets; }
    public SettingSetBook ChangeSettingSets(Func<SettingSetBook, SettingSetBook> change) { lock (gate) return sets = change(sets); }
}
