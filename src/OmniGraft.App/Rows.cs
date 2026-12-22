using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

internal abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// An empty name tells the window that everything on the object may have changed.
    protected void Changed([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new(name));

    protected void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name);
    }
}

/// <summary>One usage limit, ready to show. Bar and Pace are percentages of the bar's length.</summary>
internal sealed record LimitRow(string Name, double Bar, string Left, string Resets, bool IsLow, double? Pace)
{
    public static LimitRow From(Limit limit, Settings settings, DateTimeOffset now, DateTimeOffset? read = null)
    {
        var left = Math.Clamp(limit.Remaining, 0, 100);
        var pace = settings.ShowPace ? Forecast.EvenPace(limit, read ?? now) : null;
        return new(Wording.Capital(limit.Name), settings.ShowUsed ? 100 - left : left,
            settings.ShowUsed ? Wording.Used(left) : Wording.Left(left),
            settings.ShowCountdown ? Wording.ResetsIn(limit.Resets, now) : Wording.Resets(limit.Resets, now),
            left < (settings.AlertBelow == 0 ? 10 : settings.AlertBelow), settings.ShowUsed ? 100 - pace : pace);
    }

    public bool ShowsPace => Pace is not null;
    public GridLength BeforePace => new(Pace ?? 0, GridUnitType.Star);
    public GridLength AfterPace => new(100 - (Pace ?? 0), GridUnitType.Star);

    /// What a screen reader calls the item in the list.
    public override string ToString() => Spoken;
    public string LeftText => IsLow ? "Low: " + Left : Left;
    public string Spoken => string.Join(", ", new[] { Name + " limit", LeftText, Resets }.Where(t => t.Length > 0));
}

internal sealed class AccountRow(Account account, bool installed) : Observable
{
    private Account account = account;
    private bool installed = installed;
    private bool? isOpen;
    private bool isHidden;
    private SignIn? signIn;
    private IReadOnlyList<LimitRow> limits = [];
    private string usageNote = "";
    private bool usageFailed, busy, hidesEmail, showsUsed, isMatch = true, isFirst;
    private string outlook = "", plan = "", asked = "", age = "";

    public Account Account { get => account; set { account = value; Changed(""); } }
    public bool Installed { get => installed; set { installed = value; Changed(""); } }
    public bool? IsOpen { get => isOpen; set { if (isOpen != value) { isOpen = value; Changed(""); } } }
    /// Open, but with no window.
    public bool IsHidden { get => isHidden; set { if (isHidden != value) { isHidden = value; Changed(""); } } }
    public SignIn? SignIn { get => signIn; set { if (signIn != value) { signIn = value; Changed(""); } } }
    public IReadOnlyList<LimitRow> Limits { get => limits; set => Set(ref limits, value); }
    /// Stands in for the bars, or explains why they are old.
    public string UsageNote { get => usageNote; set { if (usageNote != value) { usageNote = value; Changed(""); } } }
    public bool UsageFailed { get => usageFailed; set => Set(ref usageFailed, value); }
    public bool Busy { get => busy; set { busy = value; Changed(""); } }

    /// What to expect: when a limit runs out, and resets that are saved up.
    public string Outlook { get => outlook; set => Set(ref outlook, value); }
    public string Plan { get => plan; set { if (plan != value) { plan = value; Changed(""); } } }
    public bool HidesEmail { get => hidesEmail; set { if (hidesEmail != value) { hidesEmail = value; Changed(""); } } }
    public bool ShowsUsed { get => showsUsed; set { if (showsUsed != value) { showsUsed = value; Changed(""); } } }
    /// Fits what the person searches for.
    public bool IsMatch { get => isMatch; set => Set(ref isMatch, value); }
    /// The first one shown, so it needs no line above it.
    public bool IsFirst { get => isFirst; set => Set(ref isFirst, value); }

    /// Beside the figures: how a refresh of this account goes, or how old they are.
    public string ReadNote => asked.Length > 0 ? asked : age;
    public string Asked { get => asked; set { if (asked != value) { asked = value; Changed(nameof(ReadNote)); } } }
    public string Age { get => age; set { if (age != value) { age = value; Changed(nameof(ReadNote)); } } }
    public DateTimeOffset? AskedAt { get; set; }

    public bool Reading { get; set; }
    /// Figures from the last time OmniGraft ran.
    public bool Restored { get; set; }
    /// The last time OmniGraft looked, even if there was nothing to ask the service.
    public DateTimeOffset? LastTried { get; set; }
    public DateTimeOffset? WaitUntil { get; set; }
    /// Readings that have failed since one worked.
    public int Failures { get; set; }
    public DateTimeOffset? LastRead { get; set; }
    public DateTimeOffset? LastSuccess { get; set; }
    public IReadOnlyList<Limit> RawLimits { get; set; } = [];
    public SavedResets? SavedResets { get; set; }

    private string App => Providers.Label(account.Provider);
    public string Name => account.IsDefault ? "Default" : account.Name;
    public string FullName => account.IsDefault ? $"{App} default account" : $"{App} account {account.Name}";
    public string Origin => account.IsDefault ? $"{App}’s own account" : account.Imported ? "From Claude Graft" : "";
    public string Identity => signIn switch
    {
        null => "Checking sign-in…",
        { SignedIn: false } => "Not signed in",
        { Email.Length: > 0 } when hidesEmail => "Signed in, email hidden",
        { Email: { Length: > 0 } email } => email,
        { SignedIn: true } => "Signed in",
        _ => "Can’t tell whether it’s signed in",
    };
    public string State => isOpen switch { true when isHidden => "Open, hidden", true => "Open", false => "Closed", null => "" };
    public bool ShowsOpen => isOpen == true;
    public string PlanText => plan.Length > 0 && signIn?.SignedIn != false ? plan + " plan" : "";
    public string Group => account.Group ?? "";
    public string Note => account.Note ?? "";
    /// The default account is the app's own, so it can't be renamed, moved or removed here.
    public bool IsExtra => !account.IsDefault;

    public bool Matches(string search) => search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
        new[] { FullName, Origin, Group, Note, PlanText, hidesEmail ? "" : Identity }.Any(t => t.Contains(word, StringComparison.CurrentCultureIgnoreCase)));

    // The default account belongs to the app, so it can be brought forward but not closed from here.
    // With no window there is nothing to close, and the person needs a way to get the window back.
    public bool WillClose => isOpen == true && !isHidden && !account.IsDefault;
    public bool CanQuit => isOpen == true && !account.IsDefault;
    public string Action => busy ? (WillClose ? "Closing…" : "Opening…") : WillClose ? "Close" : isOpen == true ? "Show" : "Open";
    public string ActionSpoken => $"{Action} {FullName}";
    public string MenuSpoken => $"More for {FullName}";
    public string Spoken => string.Join(", ", new[] { FullName, Group, Origin, State, Identity, PlanText, Note }.Where(t => t.Length > 0));

    /// What a screen reader calls the item in the list.
    public override string ToString() => Spoken;

    public double? LowestLeft => RawLimits.Count == 0 ? null : RawLimits.Min(l => l.Remaining);
    /// In a small space, "sign in first" says it all.
    public string ShortNote => signIn is { SignedIn: false } ? "Not signed in" : usageNote;
    public bool ShowsInPanel => !account.Paused;
    public bool ChecksUsage => !account.Paused;
    /// Never "Close": the panel is for looking and opening.
    public string PanelAction => isOpen == true ? "Show" : "Open";
    public string PanelActionSpoken => $"{PanelAction} {FullName}";
    public string TrayText => LowestLeft is { } left ? $"{Name}: {(showsUsed ? Wording.Used(left) : Wording.Left(left))}" : Name;
}

internal sealed class AppGroup(Provider provider) : Observable
{
    private bool installed = true;

    public Provider Provider { get; } = provider;
    public string Label => Providers.Label(Provider);
    /// What a screen reader calls the item in the list.
    public override string ToString() => Label;
    public ObservableCollection<AccountRow> Rows { get; } = [];
    public bool Installed { get => installed; set { installed = value; Changed(""); } }
    public string Missing => installed ? "" : $"{Label} for Windows isn’t installed on this PC.";
    public bool HasRows => Rows.Count > 0;
    public bool ShowsInPanel => Rows.Any(r => r.ShowsInPanel);
    public bool HasMatch { get; private set; }
    public bool ShowsGroup { get; private set; } = true;

    /// Shows the rows that fit the search, and the app itself when nothing is searched for.
    public void Arrange(string search)
    {
        var first = true;
        foreach (var row in Rows)
        {
            row.IsMatch = row.Matches(search);
            row.IsFirst = row.IsMatch && first;
            first &= !row.IsMatch;
        }
        HasMatch = !first;
        ShowsGroup = HasMatch || search.Length == 0;
        Changed("");
    }
}
