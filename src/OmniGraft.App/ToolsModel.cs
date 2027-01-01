using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One account that has the chosen thing, with what can be done with it there.</summary>
internal sealed class ToolPlace(AccountRow row, Tool tool) : Observable
{
    public AccountRow Row => row;
    public Tool Tool => tool;
    public string Name { get; } = row.FullName;
    public string State { get; } = string.Join(" · ", new[]
    {
        tool.IsOn switch { true => Phrase.Of("On"), false => Phrase.Of("Off"), _ => "" },
        tool.IsOfApp ? Phrase.Of("In the Claude app") : "",
        tool.IsShared ? Phrase.Of("One folder for all accounts") : "",
        tool.From.Length > 0 ? Phrase.Of($"From {tool.From} on GitHub") : "",
    }.Where(s => s.Length > 0));
    public bool CanSwitch { get; } = ToolShelf.CanSwitch(row.Account, tool);
    public bool CanRemove { get; } = ToolShelf.CanRemove(row.Account, tool);
    public bool CanTest { get; } = tool.Kind == ToolKind.Server;
    public string TestSpoken => $"{Phrase.Of("Test")}{Phrase.Comma}{Name}";
    public bool CanLook { get; } = ToolShelf.CanUpdate(row.Account, tool);
    public string LookSpoken => $"{Phrase.Of("Look for a newer version")}{Phrase.Comma}{Name}";
    public bool CanUpdate { get; } = PluginUpdate.Can(row.Account, tool);
    public string UpdateSpoken => $"{Phrase.Of("Update…")}{Phrase.Comma}{Name}";
    public bool CanEdit { get; } = ToolShelf.TextOf(tool) is not null;
    public string SwitchWord => tool.IsOn == true ? Phrase.Of("Switch off") : Phrase.Of("Switch on");
    public string SwitchSpoken => $"{SwitchWord}{Phrase.Comma}{Name}";
    public string EditSpoken => $"{Phrase.Of("Edit")}{Phrase.Comma}{Name}";
    public string ShowSpoken => $"{Phrase.Of("Show in folder")}{Phrase.Comma}{Name}";
    public string RemoveSpoken => $"{Phrase.Of("Remove…")}{Phrase.Comma}{Name}";
    /// Below its buttons.
    public string Answer { get; set => Set(ref field, value); } = "";
}

/// <summary>One thing, whichever accounts have it.</summary>
internal sealed class ToolRow : TalkRow
{
    private readonly bool isFirst, isLast;

    public ToolRow(string key, IReadOnlyList<ToolPlace> places, bool isFirst, bool isLast)
    {
        (Key, Places, this.isFirst, this.isLast) = (key, places, isFirst, isLast);
        var tool = places[0].Tool;
        Kind = tool.Kind;
        // Of a project, whose folder is its name.
        Name = tool.Kind == ToolKind.Memory ? HiddenNames.Folder(tool.Name) : HiddenNames.Own(tool.Name);
        What = HiddenNames.Own(places.Select(p => p.Tool.What).FirstOrDefault(w => w.Length > 0) ?? "");
        var names = places.Select(p => p.Name).Distinct().ToList();
        Where = names.Count == 1 ? names[0] : Phrase.Count(names.Count, $"1 account", $"{Numbers.Count(names.Count):count} accounts");
        var off = places.Count(p => p.Tool.IsOn == false);
        Off = off == 0 ? "" : off == places.Count ? Phrase.Of("Off") : Phrase.Of($"Off in {Numbers.Count(off)} of {Numbers.Count(places.Count)}");
        var hands = places.SelectMany(p => p.Tool.Hands).Distinct().ToList();
        Hands = hands.Count == 0 ? "" : Phrase.Of($"It is given: {string.Join(Phrase.Comma, hands)}. OmniGraft doesn’t show the values.");
        Heading = isFirst ? KindName(tool.Kind) : "";
        Spoken = string.Join(Phrase.Comma, new[] { Name, KindName(Kind), What, Where, Off }.Where(s => s.Length > 0));
    }

    public string Key { get; }
    public ToolKind Kind { get; }
    public IReadOnlyList<ToolPlace> Places { get; }
    public string Name { get; }
    public string What { get; }
    public string Where { get; }
    public string Off { get; }
    public string Hands { get; }
    public string KindText => KindName(Kind);
    public string Icon => IconOf(Kind);
    public string Spoken { get; }
    public string Under => string.Join(" · ", new[] { Off, Where }.Where(s => s.Length > 0));
    public override string Heading { get; }
    public override bool IsFirst => isFirst;
    public override bool IsLast => isLast;
    public override string ToString() => Spoken;

    internal static string KindName(ToolKind kind) => kind switch
    {
        ToolKind.Server => Phrase.Of("Connected tools (MCP servers)"), ToolKind.Skill => Phrase.Of("Skills"), ToolKind.Command => Phrase.Of("Commands and prompts"), ToolKind.Agent => Phrase.Of("Helper agents"),
        ToolKind.Plugin => Phrase.Of("Plugins"), ToolKind.Hook => Phrase.Of("Hooks (commands that run by themselves)"), ToolKind.Instructions => Phrase.Of("Instructions"), _ => Phrase.Of("Memory"),
    };
    internal static string IconOf(ToolKind kind) => kind switch
    {
        ToolKind.Server => "\uE839", ToolKind.Skill => "\uE82D", ToolKind.Command => "\uE756", ToolKind.Agent => "\uE99A", ToolKind.Plugin => "\uEA86", ToolKind.Hook => "\uE945", ToolKind.Instructions => "\uE8A5", _ => "\uE8F1",
    };
}

/// <summary>Everything the assistants of all accounts work with, in one list. Used from the UI thread only.</summary>
internal sealed partial class ToolsModel(MainModel main) : Observable
{
    private const string Every = "";
    private IReadOnlyList<(AccountRow Row, ToolList List)> found = [];
    private int reading;
    private bool hasRead, relisting;

    public IReadOnlyList<ToolRow> Rows { get; private set; } = [];
    public ToolRow? Selected { get; set { if (field == value || value is null && relisting) return; field = value; Changed(""); } }
    public bool HasSelected => Selected is not null;
    public bool HasPane => HasSelected || Answer.Length > 0;

    public IReadOnlyList<KeyValuePair<string, string>> AccountChoices { get; private set; } = [new(Every, Phrase.Of("All accounts"))];
    public IReadOnlyList<KeyValuePair<string, string>> KindChoices { get; } = [new(Every, Phrase.Of("Everything")), .. Enum.GetValues<ToolKind>().Select(k => new KeyValuePair<string, string>(k.ToString(), ToolRow.KindName(k)))];
    public string Account { get => relisting ? null! : field; set { if (value is null || field == value) return; field = value; Changed(); List(); } } = Every;
    public string Kind { get; set { if (value is null || field == value) return; field = value; Changed(); List(); } } = Every;
    public string Search { get; set { if (field == value) return; field = value; Changed(); List(); } } = "";

    /// What came of a removal, as the line it was done in is gone.
    public string Answer { get; private set; } = "";
    private Func<Task<(string Answer, bool Worked)>>? back;
    private long removed;
    public bool CanPutBack => back is not null && !IsBusy;
    public bool HasBack => back is not null;
    /// It is only here, with its keys, so an update waits for the person a while.
    public bool HoldsBack => HasBack && Environment.TickCount64 - removed < 3_600_000;
    public bool IsBusy { get; private set { field = value; Changed(""); } }
    public bool IsFree => !IsBusy;

    public string Status => !hasRead ? Phrase.Of("Looking…") : Rows.Count == 0 ? "" : Phrase.Count(Rows.Count, $"1 thing", $"{Numbers.Count(Rows.Count):count} things");
    /// Those boxes stay in sight, as nobody would know why things are missing.
    public bool IsFiltered => Account != Every || Kind != Every;
    public string Problem { get; private set; } = "";
    public string EmptyText => !hasRead || Rows.Count > 0 ? "" : found.All(f => f.List.Tools.Count == 0)
        ? Phrase.Of("Nothing found yet. Connected tools, skills, plugins, hooks and instructions that you add in Claude Code, Codex or another app show up here.")
        : Phrase.Of("Nothing fits. Change the search or the choices above.");

    /// Assistants without an account that have a folder on this PC.
    private IReadOnlyList<OtherAssistant> others = [];
    public bool HasOthers => others.Count > 0;
    private string OthersNames => others.Count == 2 ? Phrase.Of($"{OtherAssistants.NameOf(others[0])} and {OtherAssistants.NameOf(others[1])}") : string.Concat(others.Select(OtherAssistants.NameOf));
    public string OthersText => HasOthers ? Phrase.Of($"Also on this PC: {OthersNames}") : "";
    /// Where there is no room for the line before it.
    public string OthersButton => HasOthers ? Phrase.Of($"_Files of {OthersNames}…") : "";
    public string OthersSpoken => HasOthers ? Phrase.Of($"Files and memory of {OthersNames}") : "";

    public bool CanCopy => CopySources.Count > 0;
    /// Those with something that another account could get.
    public IReadOnlyList<AccountRow> CopySources => [.. found.Where(f => CopyTargets(f.Row).Count > 0 && f.List.Tools.Any(t => (t.Kind is ToolKind.Server or ToolKind.Skill or ToolKind.Command or ToolKind.Agent || t.Kind == ToolKind.Hook && t.Key.Length > 0) && !t.IsShared)).Select(f => f.Row)];
    public IReadOnlyList<AccountRow> CopyTargets(AccountRow from) => [.. found.Where(f => f.Row != from && ToolShelf.CanChange(f.Row.Account)).Select(f => f.Row)];
    /// What one has and the other hasn't.
    public IReadOnlyList<Tool> Missing(AccountRow from, AccountRow to)
    {
        // Many hooks share a name, which is only the moment they are for.
        static string Its(Tool t) => t.Kind == ToolKind.Hook ? t.Does : t.Name.ToUpperInvariant();
        var there = ToolsOf(to).Select(t => (t.Kind, Its(t), t.IsOfApp)).ToHashSet();
        return [.. ToolsOf(from).Where(t => ToolShelf.CanCopy(t, from.Account, to.Account) && !there.Contains((t.Kind, Its(t), t.IsOfApp && to.Provider == Provider.Claude)))];
    }
    private IReadOnlyList<Tool> ToolsOf(AccountRow row) => found.FirstOrDefault(f => f.Row == row).List?.Tools ?? [];
    /// Where the chosen thing can go to, from the first account that can give it.
    public ToolPlace? CopyFrom => Selected?.Places.FirstOrDefault(p => CopyTargets(p.Row).Any(to => Missing(p.Row, to).Contains(p.Tool)));
    public bool CanCopySelected => IsFree && CopyFrom is not null;
    /// Why the buttons are few.
    public string Note => Selected is { Kind: ToolKind.Plugin } plugin ? plugin.Places.Any(p => p.CanUpdate) ? ""
            : plugin.Places.All(p => p.Row.Account.IsDefault) ? Phrase.Of("OmniGraft reads the accounts of the apps themselves and changes nothing in them. It changes only accounts that you added.")
            : Phrase.Of("This plugin is updated in the app itself. It has no command for that which OmniGraft could use.")
        : Selected is not { Kind: ToolKind.Server or ToolKind.Skill or ToolKind.Command or ToolKind.Agent } row || row.Places.All(p => p.CanRemove || p.CanSwitch) ? ""
        : row.Places.All(p => p.Row.Account.IsDefault) ? Phrase.Of("OmniGraft reads the accounts of the apps themselves and changes nothing in them. It changes only accounts that you added.")
        : row.Places.Any(p => p.Tool.IsShared) ? Phrase.Of("What is in a folder for all accounts stays as it is, as a change would count for each of them.")
        : Phrase.Of("Codex and Grok keep their connected tools in a file with all their settings. OmniGraft reads it and doesn’t write to it.");

    public async Task ReadAsync()
    {
        var its = ++reading;
        IReadOnlyList<(AccountRow Row, ToolList List)> now;
        try { now = await main.ReadToolsAsync(); Problem = ""; }
        catch (Exception e) when (e is not OutOfMemoryException) { now = found; Problem = App.Problem.Describe(e, Phrase.Of("The tools and skills couldn’t be read.")); }
        var here = await main.OtherAssistantsAsync();
        if (its != reading) return;
        (found, hasRead, others) = (now, true, here);
        Relist();
    }

    /// Over an update of OmniGraft. What was changed since then stays.
    internal LeftPage Noted() => new() { Search = Search, Account = Account, Part = Kind, Chosen = Selected?.Key ?? "" };
    internal void PutBack(LeftPage left, bool chooses)
    {
        if (Account == Every && AccountChoices.Any(a => a.Key == left.Account)) Account = left.Account;
        if (Kind == Every && KindChoices.Any(k => k.Key == left.Part)) Kind = left.Part;
        if (Search.Length == 0) Search = left.Search;
        if (chooses && Rows.FirstOrDefault(r => r.Key == left.Chosen) is { } row) Selected = row;
    }

    /// The names were hidden, or can be seen again. All that has one is made anew.
    public void NamesChanged()
    {
        // It can have one too.
        if (HasBack) Answer = Phrase.Of("It was removed.");
        Relist();
    }

    private void Relist()
    {
        var unread = found.SelectMany(f => f.List.Unread.Select(u => Phrase.Of($"{Path.GetFileName(u)} of {f.Row.FullName}"))).ToList();
        if (unread.Count > 0) Problem = Phrase.Of($"Some of it can’t be read, so something can be missing here: {string.Join(Phrase.Comma, unread)}");
        if (found.All(f => Figures.KeyOf(f.Row.Account) != Account)) Account = Every;
        // The box would show nothing if its list changed under a choice, so it has none meanwhile.
        relisting = true;
        Changed(nameof(Account));
        AccountChoices = [new(Every, Phrase.Of("All accounts")), .. found.Select(f => new KeyValuePair<string, string>(Figures.KeyOf(f.Row.Account), f.Row.FullName))];
        Changed(nameof(AccountChoices));
        relisting = false;
        Changed(nameof(Account));
        // What can be put back stays until it is, or until something else is removed.
        if (!HasBack) Answer = "";
        List();
    }

    private void List()
    {
        var chosen = Selected?.Key;
        var its = new Dictionary<string, List<ToolPlace>>();
        foreach (var (row, list) in found)
        {
            if (Account != Every && Figures.KeyOf(row.Account) != Account) continue;
            // An account can have the same hook twice.
            foreach (var same in list.Tools.GroupBy(KeyOf))
                foreach (var (tool, i) in same.Select((t, i) => (t, i)))
                {
                    var key = $"{same.Key}|{i}|{(tool.Kind is ToolKind.Instructions or ToolKind.Memory ? Figures.KeyOf(row.Account) : "")}";
                    if (!its.TryGetValue(key, out var places)) its[key] = places = [];
                    places.Add(new(row, tool));
                }
        }
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rows = new List<ToolRow>();
        foreach (var group in its.Where(p => Kind == Every || p.Value[0].Tool.Kind.ToString() == Kind).GroupBy(p => p.Value[0].Tool.Kind).OrderBy(g => g.Key))
        {
            var fits = group.Select(p => (p.Key, p.Value, Row: new ToolRow(p.Key, p.Value, false, false))).Where(p => words.All(w => Fits(p.Row, w)))
                .OrderBy(p => p.Row.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Row.Where, StringComparer.CurrentCultureIgnoreCase).ToList();
            rows.AddRange(fits.Select((p, i) => new ToolRow(p.Key, p.Value, i == 0, i == fits.Count - 1)));
        }
        relisting = true;
        Rows = rows;
        Changed(nameof(Rows));
        relisting = false;
        Selected = rows.FirstOrDefault(r => r.Key == chosen) ?? rows.FirstOrDefault();
        Changed("");
        static string KeyOf(Tool t) => $"{t.Kind}|{t.Name.ToUpperInvariant()}|{(t.Kind == ToolKind.Hook ? t.What : "")}|{t.IsOfApp}";
        static bool Fits(ToolRow row, string word) => row.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || row.What.Contains(word, StringComparison.CurrentCultureIgnoreCase) || row.Places.Any(p => p.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    /// The answer stands below the buttons, also after the list was read again.
    public async Task SwitchAsync(ToolPlace place)
    {
        if (IsBusy) return;
        IsBusy = true;
        var answer = await main.SwitchToolAsync(place.Row, place.Tool, place.Tool.IsOn != true);
        await ReadAsync();
        IsBusy = false;
        if (Selected?.Places.FirstOrDefault(p => p.Row == place.Row) is { } now) now.Answer = answer;
    }

    public async Task TestAsync(ToolPlace place)
    {
        if (IsBusy) return;
        (IsBusy, place.Answer) = (true, Phrase.Of("Asking it. The first time can take a minute."));
        place.Answer = await main.TestToolAsync(place.Row, place.Tool);
        IsBusy = false;
    }

    public IReadOnlyList<AccountRow> Receivers(ToolKind kind) => [.. found.Where(f => ToolShelf.CanAdd(f.Row.Account, kind)).Select(f => f.Row)];
    public bool CanAdd => Receivers(ToolKind.Skill).Count > 0;
    public async Task<(string Answer, bool Worked)> AddAsync(AccountRow to, ToolKind kind, string name, string text, string hands, string? folder)
    {
        var its = await main.AddToolAsync(to, kind, name, text, hands, folder);
        if (its.Worked) await ReadAsync();
        return its;
    }

    public async Task<(string Answer, bool Worked)> AddHookAsync(AccountRow to, string when, string tools, string command)
    {
        var its = await main.AddHookAsync(to, when, tools, command);
        if (its.Worked) await ReadAsync();
        return its;
    }

    public async Task RemoveAsync(ToolPlace place)
    {
        if (IsBusy) return;
        IsBusy = true;
        var (answer, worked, putBack) = await main.RemoveToolAsync(place.Row, place.Tool);
        if (worked) { await ReadAsync(); (Answer, back, removed) = (answer, putBack, Environment.TickCount64); }
        else place.Answer = answer;
        IsBusy = false;
    }

    public async Task PutBackAsync()
    {
        if (IsBusy || back is not { } its) return;
        IsBusy = true;
        var (answer, worked) = await its();
        if (worked) back = null;
        await ReadAsync();
        Answer = answer;
        IsBusy = false;
    }

    public async Task<string> CopyAsync(IReadOnlyList<Tool> tools, AccountRow from, AccountRow to)
    {
        var answer = await main.CopyToolsAsync(tools, from, to);
        await ReadAsync();
        return answer;
    }

    public async Task OpenAsync(ToolPlace place, bool edits) => place.Answer = await main.OpenToolAsync(place.Tool, edits) ?? "";
}
