using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Every choice the person can make. Each one is saved as it is made.</summary>
internal partial class SettingsWindow : Window
{
    public SettingsWindow(MainModel model)
    {
        DataContext = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
    }
}
