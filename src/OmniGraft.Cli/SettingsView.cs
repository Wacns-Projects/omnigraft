using System.Text.Json.Nodes;
using OmniGraft.Core;

/// <summary>The choices of the Settings page in a terminal: to list, read and change them. Its own words are plain ASCII, as an older console has no others.</summary>
internal static class SettingsView
{
    public const string Usage = "omnigraft settings [<setting> [<value>]] [--yes|--json]";
    public const string Rest = "Everything else is chosen in OmniGraft's window, under Settings: lists and orders, levels for each account, sounds, fonts, zoom, screens, keys, dictation, your own proxy, starting with Windows and programs of your own.";
    /// Long enough for a window that is just starting or ending.
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(12);
    /// How long the window has for an answer once it was asked.
    internal static TimeSpan ToAnswer { get; set; } = TimeSpan.FromSeconds(20);

    private static Setting Find(string name) => SettingTable.Find(name) ?? throw new UsageError($"There is no setting called '{name}'. Run 'omnigraft settings' to see them. " + Rest);
    private static string Said(SettingValue value) => value.About.Length > 0 ? $"{value.Word} ({value.About})" : value.Word;

    public static object Json(JsonObject own, string? name)
    {
        static object One(Setting s, JsonObject own) => new { name = s.Name, group = s.Group, title = s.Title, value = s.In(own).Word, standard = s.Standard, choices = s.Values.Select(v => v.Word).ToArray(), needs = s.Needs?.Invoke(own) };
        return name is null ? SettingTable.All.Select(s => One(s, own)).ToArray() : One(Find(name), own);
    }

    public static IEnumerable<string> List(JsonObject own)
    {
        var (names, values) = (SettingTable.All.Max(s => s.Name.Length), SettingTable.All.Max(s => s.In(own).Word.Length));
        foreach (var group in SettingTable.All.GroupBy(s => s.Group))
        {
            yield return group.Key;
            foreach (var s in group) yield return $"  {s.Name.PadRight(names)}  {s.In(own).Word.PadRight(values)}  {s.Title}";
            yield return "";
        }
        yield return "To see the choices of one: omnigraft settings <setting>. To change it: omnigraft settings <setting> <value>.";
        yield return Rest;
    }

    public static IEnumerable<string> Show(JsonObject own, string name)
    {
        var its = Find(name);
        yield return $"{its.Group}: {its.Title}";
        yield return $"  Now:      {Said(its.In(own))}";
        yield return its.Values.Count > 12 ? $"  Choices:  every half hour from {its.Values[0].Word} to {its.Values[^1].Word}" : $"  Choices:  {string.Join(", ", its.Values.Select(Said))}";
        yield return $"  At first: {its.Standard}";
        if (its.Needs?.Invoke(own) is { } why) yield return why;
        if (its.Warning is { } warning) yield return $"With {warning.Word}: {warning.Text}";
    }

    /// While the window runs it changes the setting itself, as it would otherwise save the old one again.
    /// <param name="confirm">Gets what to know first, and says whether to go on.</param>
    public static IEnumerable<string> Change(string root, string name, string word, string version, Func<string, bool> confirm)
    {
        var its = Find(name);
        var value = its.Find(word) ?? throw new UsageError($"'{word}' isn't a choice for {its.Name}. " + string.Join(Environment.NewLine, Show([], its.Name).Skip(2).Take(1).Select(l => l.Trim())));
        // Also while a window runs: it would replace a damaged file with what it has itself.
        var before = SettingsFile.Look(root);
        if (its.Refusal(before, value) is { } why) throw new GraftException(why);
        var was = its.In(before);
        if (was != value && its.WarningFor(value) is { } warning && !confirm(warning)) return ["Nothing was changed."];
        var isHere = false;
        var answer = RunningApp.AskOrDo(root, new(AppAsk.Set, its.Name, value.Word), () =>
        {
            isHere = true;
            SettingsFile.Change(root, its, value, version);
            return new(true, "");
        }, Patience, ToAnswer) ?? throw new GraftException("The open OmniGraft didn't answer, so nothing was changed. If it was just updated, quit it and open it again. You can also change this in its window.");
        if (!answer.Done) throw new GraftException(answer.Say);
        if (its.In(SettingsFile.Look(root)) != value) throw new GraftException("The open OmniGraft took it, but it isn't in the settings file. Look in its window whether it was changed.");
        return [(was == value ? $"{its.Title}: {value.Word}, as before." : $"{its.Title}: {was.Word} -> {value.Word}.") + (isHere ? "" : " The open OmniGraft uses it at once.")];
    }
}
