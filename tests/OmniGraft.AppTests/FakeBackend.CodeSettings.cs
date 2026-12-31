using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public Dictionary<string, string> CodeValues { get; } = [];
    public Dictionary<string, SettingAbove> CodeAbove { get; } = [];
    public PermissionRules CodeRules { get; set; } = PermissionRules.None;
    public string? CodeWhyNot { get; set; }
    public Exception? CodeProblem { get; set; }
    public IReadOnlyDictionary<string, string>? CodeSaved { get; private set; }
    private SettingSetBook sets = new();

    public CodeSettingsRead ReadCodeSettings(Account account, string? project) =>
        new(@"C:\nowhere\settings.json", CodeSettings.All(account.Provider).ToDictionary(s => s.Key, s => CodeValues.GetValueOrDefault(s.Key, "")), project is null ? new Dictionary<string, SettingAbove>() : CodeAbove, CodeRules, [], CodeWhyNot);
    public void SaveCodeSettings(Account account, IReadOnlyDictionary<string, string> changed, PermissionRules? rules)
    {
        if (CodeProblem is { } e) throw e;
        CodeSaved = changed;
        foreach (var (key, value) in changed) CodeValues[key] = value;
        CodeRules = rules ?? CodeRules;
    }
    public SettingSetBook SettingSets() => sets;
    public SettingSetBook ChangeSettingSets(Func<SettingSetBook, SettingSetBook> change) => sets = change(sets);
}
