using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>How much of the PC OmniGraft uses, in Settings.</summary>
internal partial class PaceBox : UserControl
{
    public PaceBox()
    {
        InitializeComponent();
        Languages.Dress(this);
    }
}
