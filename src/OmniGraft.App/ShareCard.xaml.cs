using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>The picture itself. It has the same size whatever the size of the text in Windows, and the same font.</summary>
internal partial class ShareCard : UserControl
{
    public ShareCard()
    {
        InitializeComponent();
        Languages.Dress(this);
        AppFont.KeepUsual(this);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// For a screen reader it is one picture, whose name says all of it.
    private sealed class Peer(ShareCard card) : UserControlAutomationPeer(card)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override List<AutomationPeer>? GetChildrenCore() => null;
    }
}
