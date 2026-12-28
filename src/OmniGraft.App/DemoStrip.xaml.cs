using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Says on every page that this is the demo, so that nobody takes its accounts for their own.</summary>
internal partial class DemoStrip : UserControl
{
    public DemoStrip()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    internal void Show(DemoScene scene, Action close)
    {
        Words.Text = Phrase.Of($"Demo: {scene.Name}. Everything here is made up, and nothing changes your accounts.");
        CloseButton.Click += (_, _) => close();
        Visibility = Visibility.Visible;
    }
}
