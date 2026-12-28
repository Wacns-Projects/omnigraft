using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One choice that came from another PC, with its box.</summary>
internal sealed class SyncBackLine(SyncBack its)
{
    public SyncBack Its => its;
    public bool Chosen { get; set; }
    public string About => its.Both ? $"{its.Text}. {Phrase.Of("Changed here too, before the other PC did.")}" : its.Text;
}

/// <summary>What came from another PC, to put back what was here before.</summary>
internal partial class SyncBackDialog : Window
{
    private readonly IReadOnlyList<SyncBackLine> lines;
    public IReadOnlyList<string> Chosen => [.. lines.Where(l => l.Chosen).Select(l => l.Its.Property)];
    public bool KeepsAll { get; private set; }

    public SyncBackDialog(IReadOnlyList<SyncBack> all)
    {
        InitializeComponent();
        Languages.Dress(this);
        List.ItemsSource = lines = [.. all.OrderByDescending(b => b.Both).Select(b => new SyncBackLine(b))];
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 460);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => Cancel.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    private void Count(object sender, RoutedEventArgs e) => Accept.IsEnabled = Chosen.Count > 0;
    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Keep(object sender, RoutedEventArgs e) { KeepsAll = true; DialogResult = true; }
}
