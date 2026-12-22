using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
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

/// <summary>One usage limit, ready to show.</summary>
internal sealed record LimitRow(string Name, double Remaining, string Left, string Resets, bool IsLow)
{
    public static LimitRow From(Limit limit, double lowBelow, DateTimeOffset now) =>
        new(Wording.Capital(limit.Name), Math.Clamp(limit.Remaining, 0, 100), Wording.Left(limit.Remaining),
            Wording.Resets(limit.Resets, now), limit.Remaining < lowBelow);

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
    private bool usageFailed, busy;

    public Account Account { get => account; set { account = value; Changed(""); } }
    public bool Installed { get => installed; set { installed = value; Changed(""); } }
    public bool? IsOpen { get => isOpen; set { if (isOpen != value) { isOpen = value; Changed(""); } } }
    /// Open, but with no window.
    public bool IsHidden { get => isHidden; set { if (isHidden != value) { isHidden = value; Changed(""); } } }
    public SignIn? SignIn { get => signIn; set { if (signIn != value) { signIn = value; Changed(""); } } }
    public IReadOnlyList<LimitRow> Limits { get => limits; set => Set(ref limits, value); }
    /// Stands in for the bars, or explains why they are old.
    public string UsageNote { get => usageNote; set => Set(ref usageNote, value); }
    public bool UsageFailed { get => usageFailed; set => Set(ref usageFailed, value); }
    public bool Busy { get => busy; set { busy = value; Changed(""); } }

    public bool Reading { get; set; }
    public DateTimeOffset? LastRead { get; set; }
    public DateTimeOffset? LastSuccess { get; set; }
    public IReadOnlyList<Limit> RawLimits { get; set; } = [];

    private string App => Providers.Label(account.Provider);
    public string Name => account.IsDefault ? "Default" : account.Name;
    public string FullName => account.IsDefault ? $"{App} default account" : $"{App} account {account.Name}";
    public string Origin => account.IsDefault ? $"{App}’s own account" : account.Imported ? "From Claude Graft" : "";
    public string Identity => signIn switch
    {
        null => "Checking sign-in…",
        { SignedIn: false } => "Not signed in",
        { Email: { Length: > 0 } email } => email,
        { SignedIn: true } => "Signed in",
        _ => "Can’t tell whether it’s signed in",
    };
    public string State => isOpen switch { true when isHidden => "Open, hidden", true => "Open", false => "Closed", null => "" };
    public bool ShowsOpen => isOpen == true;
    public bool HasMenu => !account.IsDefault;

    // The default account belongs to the app, so it can be brought forward but not closed from here.
    // With no window there is nothing to close, and the person needs a way to get the window back.
    public bool WillClose => isOpen == true && !isHidden && !account.IsDefault;
    public bool CanQuit => isOpen == true && !account.IsDefault;
    public string Action => busy ? (WillClose ? "Closing…" : "Opening…") : WillClose ? "Close" : isOpen == true ? "Show" : "Open";
    public string ActionSpoken => $"{Action} {FullName}";
    public string MenuSpoken => $"More for {FullName}";
    public string Spoken => string.Join(", ", new[] { FullName, Origin, State, Identity }.Where(t => t.Length > 0));

    /// What a screen reader calls the item in the list.
    public override string ToString() => Spoken;

    public double? LowestLeft => RawLimits.Count == 0 ? null : RawLimits.Min(l => l.Remaining);
    public string TrayText => LowestLeft is { } left ? $"{Name}: {Wording.Left(left)}" : Name;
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
    public void RowsChanged() => Changed(nameof(HasRows));
}
