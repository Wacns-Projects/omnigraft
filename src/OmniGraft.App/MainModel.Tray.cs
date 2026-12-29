using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One icon by the clock. Shown is the percentage as the person wants to read it, left or used, and null when there is no figure of now.
/// The mark is a letter that no other of the icons has.</summary>
internal sealed record TrayIcon(TrayStyle Style, string Mark, double? Shown, bool IsLow, string Words, AccountRow? Row)
{
    /// Without an account there is no letter to show.
    public bool IsLogo => Mark.Length == 0;
    /// It has a dot, as an update waits.
    public bool HasDot { get; init; }
}

/// What the icons by the clock show.
internal sealed partial class MainModel
{
    /// More would crowd out the other icons, and be hard to tell apart.
    public const int MostTrayIcons = 4;

    public bool HasSeveralIcons => Settings.TrayShows == Settings.SeveralAccounts;
    public bool TrayHasLimit => Settings.TrayShows.Length > 0;

    /// Two digits leave no room for a letter, without which several icons couldn't be told apart.
    public TrayStyle? TrayStyle
    {
        get => HasSeveralIcons && Settings.TrayStyle == App.TrayStyle.Number ? App.TrayStyle.Bar : Settings.TrayStyle;
        set { if (value is { } style && style != TrayStyle) Choose(() => Settings.TrayStyle = style); }
    }
    public IReadOnlyList<Choice<TrayStyle>> TrayStyles =>
    [
        .. HasSeveralIcons ? Array.Empty<Choice<TrayStyle>>() : [new(App.TrayStyle.Number, Phrase.Of("The percentage"))],
        new(App.TrayStyle.Bar, Phrase.Of("A letter and a bar")), new(App.TrayStyle.Ring, Phrase.Of("A letter and a ring")),
    ];

    /// A list without the saved choice hands back null.
    public string? TrayLimit { get => Settings.TrayLimit; set { if (value is not null && value != Settings.TrayLimit) Choose(() => Settings.TrayLimit = value); } }
    public IReadOnlyList<Choice<string>> TrayLimitChoices
    {
        get
        {
            var there = TrayRows.SelectMany(r => r.Chosen).DistinctBy(l => l.Limit.Name).Select(l => new Choice<string>(l.Limit.Name, Wording.LimitName(l.Label))).ToList();
            if (Settings.TrayLimit.Length > 0 && there.All(l => l.Key != Settings.TrayLimit)) there.Add(new(Settings.TrayLimit, Phrase.Of($"{Wording.LimitName(Settings.TrayLimit)} (not there now)")));
            return [new("", Phrase.Of("The one with the least left")), .. there];
        }
    }

    public IReadOnlyList<string> TrayAccounts { get => Settings.TrayAccounts; set => Choose(() => Settings.TrayAccounts = [.. value]); }
    /// The accounts that can have an icon each. Without limits that can be read, it would never have a figure.
    public IReadOnlyList<AccountRow> TrayCandidates => Rows.Where(r => r.ChecksUsage).ToList();
    private List<AccountRow> SeveralRows
    {
        get
        {
            var picked = TrayCandidates.Where(r => Settings.TrayAccounts.Contains(Key(r.Account))).ToList();
            return (picked.Count > 0 ? picked : TrayCandidates.Where(r => r.StandsAt is null && r.SignIn is not { SignedIn: false })).Take(MostTrayIcons).ToList();
        }
    }

    /// The accounts that the icons are about.
    private IReadOnlyList<AccountRow> TrayRows => Settings.TrayShows switch
    {
        "" => [],
        Settings.LowestLimit => Lowest,
        Settings.SeveralAccounts => SeveralRows,
        Settings.InFront => InFront is { } row ? [row] : [],
        var key => Rows.Where(r => Key(r.Account) == key).Take(1).ToList(),
    };

    /// What is left of the chosen limit. Nothing can be used once the service has stopped the account.
    private double? TrayLeftOf(AccountRow row) => !row.IsCurrent ? null : Settings.TrayLimit.Length == 0 ? row.Usable
        : row.Chosen.Where(l => l.Limit.Name == Settings.TrayLimit).Select(l => (double?)(row.Newest.Stopped is null ? l.Limit.Remaining : 0)).FirstOrDefault();

    /// Never empty. The first one is always there, and has the dot.
    public IReadOnlyList<TrayIcon> TrayIcons => Icons is var icons && UpdateWaits ? [icons[0] with { HasDot = true }, .. icons.Skip(1)] : icons;
    private IReadOnlyList<TrayIcon> Icons
    {
        get
        {
            var rows = TrayRows;
            if (Settings.TrayShows == Settings.LowestLimit) rows = rows.Where(r => TrayLeftOf(r) is not null).OrderBy(TrayLeftOf).Take(1).ToList();
            var marks = MarksOf(rows);
            var icons = rows.Select((r, i) => IconOf(r, marks[i])).ToList();
            // Alone and without a figure, the logo says more than a letter.
            if (icons.Count > 0 && (HasSeveralIcons || icons[0].Shown is not null)) return icons;
            return [new(App.TrayStyle.Number, "", null, false, Settings.TrayShows.Length == 0 ? "" : icons.Count > 0 ? icons[0].Words : Phrase.Of("There are no figures of now to show."), null)];
        }
    }

    private TrayIcon IconOf(AccountRow row, string mark)
    {
        var its = HiddenNames.WithApp(row.Account);
        if (Settings.TrayLimit.Length > 0) its += Phrase.Comma + Inside(row.Chosen.Where(l => l.Limit.Name == Settings.TrayLimit).Select(l => l.Label).FirstOrDefault(Settings.TrayLimit));
        if (TrayLeftOf(row) is not { } left) return new(TrayStyle!.Value, mark, null, false, Phrase.Of($"{its}: no figures of now"), row);
        var low = left < Settings.RedBelow;
        // Rounded the same way as in the window. A bar or a ring still shows the last bit, as only nothing looks empty.
        var amount = left is > 0 and < 1 && TrayStyle != App.TrayStyle.Number ? left : Math.Floor(left);
        var words = Wording.Within(left, Settings.ShowUsed);
        return new(TrayStyle!.Value, mark, Math.Clamp(Settings.ShowUsed ? 100 - amount : amount, 0, 100), low, low && left > 0 ? Phrase.Of($"{its}: {words}, low") : Phrase.Of($"{its}: {words}"), row);
    }

    /// The first of the person's own initials when that is a letter, else the first letter of the name, or that of the app for its own account. When another icon has it already, the next one that is free.
    internal static IReadOnlyList<string> MarksOf(IEnumerable<AccountRow> rows)
    {
        // Never the number of another account. Where two apps have a first account, one of them has a letter of its app, as the apps’ own accounts do.
        if (HiddenNames.Hides)
        {
            var all = rows.ToList();
            var taken = new string?[all.Count];
            for (var i = 0; i < all.Count; i++) if (!all[i].Account.IsDefault && !taken.Contains(all[i].Letter)) taken[i] = all[i].Letter;
            for (var i = 0; i < all.Count; i++) taken[i] ??= (all[i].Provider switch { Provider.Claude => "CLUDE", Provider.ChatGpt => "GHTPB", Provider.Kimi => "KMYZJ", Provider.Grok => "ROKXQ", _ => "ANTIV" }).Select(c => $"{c}").First(c => !taken.Contains(c));
            return taken!;
        }
        var marks = new List<string>();
        foreach (var row in rows)
        {
            var app = row.Account.Provider switch { Provider.Claude => "C", Provider.ChatGpt => "G", Provider.Kimi => "K", Provider.Grok => "R", _ => "A" };
            // Whole signs, or an accent would be cut off its letter.
            string[] first = [row.Account.Initials ?? "", row.Account.IsDefault ? "" : row.Name];
            var others = (app + (row.Account.IsDefault ? Providers.Label(row.Account.Provider) : row.Name) + "ABCDE").Where(char.IsLetter).Select(c => char.ToUpperInvariant(c).ToString());
            marks.Add(first.Where(t => t.Length > 0 && char.IsLetter(t[0])).Select(AccountMark.First).Concat(others).First(m => !marks.Contains(m)));
        }
        return marks;
    }

    /// The percentage of the first icon by the clock, or null for the logo.
    public double? TrayLeft => TrayIcons[0].Row is { } row ? TrayLeftOf(row) : null;
}
