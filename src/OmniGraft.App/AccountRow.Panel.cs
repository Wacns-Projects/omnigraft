using OmniGraft.Core;

namespace OmniGraft.App;

/// An account in the panel by the clock, by how that is grouped and how large it is.
internal sealed partial class AccountRow
{
    private bool panelNamesApp, isCompactInPanel;

    public void ShowInPanel(bool namesApp, bool isCompact)
    {
        if ((namesApp, isCompact) == (panelNamesApp, isCompactInPanel)) return;
        (panelNamesApp, isCompactInPanel) = (namesApp, isCompact);
        Changed("");
    }

    public bool IsCompactInPanel => isCompactInPanel;
    public bool ShowsOpenInPanel => ShowsOpen && !isCompactInPanel;
    /// “Claude 2”, and not “Claudette”.
    private bool NameHasApp => Name.StartsWith(App, StringComparison.OrdinalIgnoreCase) && (Name.Length == App.Length || !char.IsLetterOrDigit(Name[App.Length]));
    private string AppInPanel => panelNamesApp && !NameHasApp ? App : "";
    /// Each app can have a “Default” or a “work”, so the app is named where neither a heading nor the name does.
    public string PanelApp => isCompactInPanel ? "" : AppInPanel;
    /// Under the name. When there is only room for one line, the button says whether it is open, and the app stands here too.
    public string PanelBrief => !isCompactInPanel ? Brief : string.Join(Phrase.Comma, new[] { AppInPanel, signIn is { SignedIn: false } ? Identity : "" }.Where(t => t.Length > 0));
    /// Below the first one. A low one always is, also one for a single kind of work, which no badge tells of.
    public IReadOnlyList<LimitRow> PanelListed => isCompactInPanel ? [.. PanelOthers.Where(l => l.IsLow)] : PanelOthers;
    /// Under the mouse and for a screen reader, where there is only room for one limit.
    public string PanelMore => isCompactInPanel && PanelTightest is { } first ? string.Join("\n", PanelOthers.Prepend(first).Select(l => l.Spoken)) : "";
    /// The button has them too. Where there is none to go to, the keyboard stops at the limits themselves.
    public bool PanelLimitsStop => PanelMore.Length > 0 && PanelOthers.Count > 0 && !(CanOpen && installed);
    public string PanelLimitsSpoken => PanelLimitsStop ? $"{FullName}\n{PanelMore}" : "";
    public string? PanelTip => PanelMore.Length > 0 ? PanelMore : null;

    private void PanelLimitsChanged()
    {
        foreach (var name in new[] { nameof(PanelTightest), nameof(PanelOthers), nameof(PanelListed), nameof(PanelMore), nameof(PanelTip), nameof(PanelLimitsStop), nameof(PanelLimitsSpoken) }) Changed(name);
    }
}

/// <summary>The first limit of an account in the panel. The keyboard and a screen reader can go to it, with all of the limits in its name, where that is the only way to them.</summary>
internal sealed class PanelLimit : System.Windows.Controls.ContentControl
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(PanelLimit its) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(its)
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Group;
        // Elsewhere it would be a group without a name around the bar.
        protected override bool IsControlElementCore() => its.Focusable;
        protected override bool IsContentElementCore() => its.Focusable;
    }
}
