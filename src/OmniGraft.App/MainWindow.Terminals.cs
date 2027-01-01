using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The window with the terminals, of which there is one.
internal partial class MainWindow
{
    private TerminalsWindow? terminals;
    /// Replaced by tests, as WebView2 can't be shown where they run.
    internal Func<TerminalsWindow> MakeTerminals { get; set; }
    internal Func<bool> CanShowTerminals { get; set; } = TerminalsWindow.CanShow;

    /// It belongs to no other window, so it can stand beside this one and stays when this one goes away.
    internal bool ShowTerminals()
    {
        if (terminals is null)
        {
            if (!CanShowTerminals())
            {
                QuestionBox.Tell(this, TerminalsWindow.Missing);
                // It was made for this window, and would wait for it unseen.
                _ = model.OwnTerminals.CloseAllAsync();
                return false;
            }
            terminals = MakeTerminals();
            KeyTip.SetKeys(terminals, model.Keys);
            WindowFamily.Follow(terminals, model);
            FollowZoomKeys(terminals);
            terminals.Closed += (_, _) => terminals = null;
            OnScreen.Centre(terminals, this);
            terminals.Show();
        }
        Bring(terminals);
        return true;
    }

    /// From a button, when names can be hidden. What programs write can have any name in it.
    internal void AskForTerminals() { if (terminals is not null || HiddenNames.MayShowReal(this)) ShowTerminals(); }
}
