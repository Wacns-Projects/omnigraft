using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Asks before caches are deleted: whose, how much, and what it means.</summary>
internal partial class CachesDialog : Window
{
    private readonly IReadOnlyList<CacheLine> lines;

    public CachesDialog(IReadOnlyList<CacheLine> lines)
    {
        this.lines = lines;
        InitializeComponent();
        List.ItemsSource = lines;
        Count(this, new());
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(460 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => Cancel.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    private void Count(object sender, RoutedEventArgs e)
    {
        var chosen = lines.Where(l => l.Chosen).Sum(l => l.Space.CanFree);
        Accept.IsEnabled = chosen > 0;
        Accept.Content = chosen > 0 ? $"Delete {StorageModel.Size(chosen)}" : "Delete";
    }

    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
