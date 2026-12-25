using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Something to do with one account. The letter after _ is its key in the menu.</summary>
internal sealed record AccountAction(string Group, string Icon, Func<AccountRow, string> Label, Func<AccountRow, bool> Fits, Action<AccountRow> Do)
{
    public bool IsLast { get; init; }
    /// The keys that do the same in the list, in words.
    public string Keys { get; init; } = "";
}

/// <summary>The same for one account, ready to show.</summary>
internal sealed record ActionLine(AccountAction Action, AccountRow Row)
{
    public string Icon => Action.Icon;
    public string Label => Action.Label(Row);
    public string Text => Label.Replace("_", "");
    public string Spoken => $"{Text.TrimEnd('…')}, {Row.FullName}";
    public string? Keys => Action.Keys.Length > 0 ? Action.Keys : null;
    public bool Removes => Action.IsLast;
}

/// <summary>Actions that belong together, under one heading.</summary>
internal sealed record ActionGroup(string Name, IReadOnlyList<ActionLine> Lines)
{
    public override string ToString() => Name;
    /// Whose web page was opened, to say so beside the button.
    public AccountRow? Opens => Name == "Open" ? Lines[0].Row : null;
    /// Whose place was changed, for the same reason.
    public AccountRow? Moves => Name == "Arrange" ? Lines[0].Row : null;

    public static IReadOnlyList<ActionGroup> Of(IEnumerable<AccountAction> all, AccountRow row) =>
        [.. all.Where(a => a.Fits(row)).GroupBy(a => a.Group).Select(g => new ActionGroup(g.Key, [.. g.Select(a => new ActionLine(a, row))]))];
}
