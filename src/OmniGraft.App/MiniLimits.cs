using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A limit the person wants in the small window, by its account's key and the service's own name for it.</summary>
internal sealed record MiniLimit(string Account, string Limit);

/// <summary>Where the small window was: its corner in real pixels, and its size in the units of WPF, as screens may be scaled differently.
/// The size is the one at a zoom of 100 %, as older versions read it too. Without a height, it is as high as what it shows.</summary>
internal sealed record MiniPlace(int Left, int Top, double Width, double Height)
{
    /// The text size of Windows it had. Older versions didn't write it.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? TextScale { get; init; }

    /// Of a window that is this large with the zoom there is.
    public static MiniPlace Of(int left, int top, double width, double height) => new(left, top, width / TextSize.Scale * TextSize.Windows, height / TextSize.Scale * TextSize.Windows) { TextScale = TextSize.Windows };
    /// How large it is now, with another zoom or text size than then.
    public (double Width, double Height) Now() => TextSize.Scale / (TextScale ?? TextSize.Windows) is var times ? (Width * times, Height * times) : default;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsUsable => Math.Abs((long)Left) < 1_000_000 && Math.Abs((long)Top) < 1_000_000 && Width is > 0 and < 20_000 && Height is >= 0 and < 20_000 && TextScale is null or (>= 0.5 and <= 10);
}

/// <summary>One account in the small window. The note says what the figures don't.</summary>
internal sealed record MiniAccount(Provider Provider, string Letter, string? Colour, string Name, IReadOnlyList<LimitRow> Limits, string Note, string Details)
{
    public string? Picture { get; init; }
    public bool Equals(MiniAccount? other) => other is not null && (Letter, Colour, Picture, Name, Note, Details) == (other.Letter, other.Colour, other.Picture, other.Name, other.Note, other.Details) && Limits.SequenceEqual(other.Limits);
    public override int GetHashCode() => (Name, Note, Details).GetHashCode();
    /// What a screen reader calls the item in the list.
    public override string ToString() => Name;
}

/// <summary>What the small window shows, from the figures that are there already.</summary>
internal static class MiniLimits
{
    public static string NameOf(AccountRow row) => HiddenNames.WithApp(row.Account, usual: Phrase.Of("default", "an account"));

    private static IEnumerable<AccountRow> Listed(MainModel model) => model.Rows.Where(r => r.ShowsInPanel && r.StandsAt is null);

    /// The accounts whose limits can be shown and chosen now, those that share an entry too.
    public static HashSet<string> There(MainModel model) => Listed(model).SelectMany(r => Keys(model, r)).ToHashSet();

    /// The line that shows the limits of this account, which can be another one that is signed in to the same.
    internal static AccountRow? RowOf(MainModel model, string account) => Listed(model).FirstOrDefault(r => Keys(model, r).Contains(account));
    internal static IReadOnlyList<AccountRow> Shown(MainModel model) => [.. Listed(model)];
    internal static (string Note, string Details) NoteOf(AccountRow row, DateTimeOffset now) => Note(row, row.HasLimits, [], now);

    /// Whatever was chosen for the mini window.
    internal static IReadOnlyList<MiniAccount> Lowests(MainModel model) =>
    [
        .. from row in Listed(model)
           where row.SignIn is not { SignedIn: false }
           let lowest = Lowest(row)
           let note = Note(row, lowest is not null, [], model.Now)
           where lowest is not null || note.Note.Length > 0
           select new MiniAccount(row.Account.Provider, row.Letter, row.Colour, NameOf(row), lowest is null ? [] : [lowest], note.Note, note.Details) { Picture = row.Picture },
    ];

    /// Choices for an account that was removed, is hidden or isn't checked don't count, but are kept in case it comes back.
    private static List<MiniLimit> Picked(MainModel model)
    {
        var there = There(model);
        return model.Settings.MiniLimits.Where(l => there.Contains(l.Account)).ToList();
    }

    /// An entry can show the limits of others that are signed in to the same account.
    private static HashSet<string> Keys(MainModel model, AccountRow row) => model.Rows.Where(r => r == row || r.StandsAt == row).Select(r => MainModel.Key(r.Account)).ToHashSet();

    public static IReadOnlyList<MiniAccount> Of(MainModel model) => [.. Rows(model).Select(r => r.Shown)];

    /// For every form of the mini window.
    internal static IReadOnlyList<(AccountRow Row, MiniAccount Shown)> Rows(MainModel model)
    {
        var picked = Picked(model);
        var all = new List<(AccountRow, MiniAccount)>();
        foreach (var row in Listed(model))
        {
            var keys = Keys(model, row);
            var wanted = picked.Where(l => keys.Contains(l.Account)).Select(l => l.Limit).ToHashSet();
            if (picked.Count > 0 ? wanted.Count == 0 : row.SignIn is { SignedIn: false }) continue;
            var limits = picked.Count == 0 ? Lowest(row) is { } lowest ? [lowest] : [] : row.AllLimits.Zip(row.Chosen).Where(l => wanted.Contains(l.Second.Limit.Name)).Select(l => l.First).ToList();
            var (note, details) = Note(row, limits.Count > 0, wanted, model.Now);
            if (limits.Count > 0 || note.Length > 0) all.Add((row, new(row.Account.Provider, row.Letter, row.Colour, NameOf(row), limits, note, details) { Picture = row.Picture }));
        }
        return all;
    }

    /// A pinned one doesn't go first here. A limit for one kind of work only counts when there is no other.
    private static LimitRow? Lowest(AccountRow row) => (row.AllLimits.Any(l => !l.IsExtra) ? row.AllLimits.Where(l => !l.IsExtra) : row.AllLimits).MinBy(l => l.Remaining);

    private static (string Note, string Details) Note(AccountRow row, bool hasLimits, HashSet<string> wanted, DateTimeOffset now) =>
        !hasLimits ? (row.PanelNote.Length > 0 ? row.PanelNote
            : row.Newest.RawLimits.Any(l => wanted.Contains(l.Name)) ? Phrase.Of("The limits chosen for this window are hidden in Settings.")
            : row.HasLimits ? Phrase.Of("The limits chosen for this window aren’t there now.") : "", "")
        : row.IsCurrent && row.Newest.Stopped is { } stopped ? (Usage.Said(stopped), "")
        : (!row.IsCurrent || row.AtWork) && row.ReadAt is { } read ? (Phrase.Of($"As of {Wording.At(read, now)}"), row.OwnNote)
        : (row.PanelAge, "");

    /// Why there is no limit at all.
    public static string WhyNone(MainModel model) =>
        model.LoadError.Length > 0 ? model.LoadError
        : model.ShowsLoading ? Phrase.Of("Loading…")
        : model.HidesEverything ? Phrase.Of("Every app is hidden. Choose in Settings which ones to show.")
        : model.Rows.Any() && !Listed(model).Any() ? Phrase.Of("Usage checks are off for every account in the list.")
        : Listed(model).Any(r => r.Newest.RawLimits.Count > 0 && !r.HasLimits) ? Phrase.Of("Every limit is hidden. Choose in Settings which ones to show.")
        : Listed(model).Any() && Listed(model).All(r => r.SignIn is { SignedIn: false }) ? Phrase.Of("No account is signed in. Open one in OmniGraft and sign in there.")
        : Phrase.Of("There are no limits to show yet. Refresh the usage in OmniGraft.");

    /// Every limit that can be chosen, with those chosen before that aren't there now.
    public static IReadOnlyList<(MiniLimit Limit, Provider App, string Account, string Name, bool Shown)> Choices(MainModel model)
    {
        var picked = Picked(model);
        return
        [
            .. from row in Listed(model)
               let keys = Keys(model, row)
               let own = picked.Where(l => keys.Contains(l.Account)).Select(l => l.Limit).ToHashSet()
               from limit in row.AllLimits.Zip(row.Chosen, (shown, l) => (l.Limit.Name, Shown: shown.Name)).Concat(own.Except(row.Chosen.Select(l => l.Limit.Name)).Select(n => (Name: n, Shown: row.Newest.RawLimits.Any(l => l.Name == n) ? Phrase.Of($"{Wording.LimitName(n)} (hidden in Settings)") : Phrase.Of($"{Wording.LimitName(n)} (not there now)"))))
               select (new MiniLimit(MainModel.Key(row.Account), limit.Name), row.Account.Provider, NameOf(row), limit.Shown, own.Contains(limit.Name)),
        ];
    }
}
