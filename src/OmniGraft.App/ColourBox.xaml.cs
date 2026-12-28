using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One accent colour in the list, with a square of it.</summary>
internal sealed record AccentLine(Accent Key, string Value, Brush Fill)
{
    public override string ToString() => Value;
}

/// <summary>An app in the key of a chart.</summary>
internal sealed record AppSquare(Provider Provider)
{
    public string Name => Providers.Label(Provider);
    public override string ToString() => Name;
}

/// <summary>The colours of controls, limits and charts, with an example in the colours there are now.</summary>
internal partial class ColourBox : UserControl
{
    /// Text has another colour as soon as the look turns light or dark, whoever turned it.
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(ColourBox), new(null, (box, _) => ((ColourBox)box).ShowAccents()));

    public ColourBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        ShowAccents();
        SetResourceReference(InkProperty, "TextFillColorPrimaryBrush");
        Columns.ItemsSource = new[] { Column(0.3, 0.2, 0.2, 0.15, 0.15), Column(0.2, 0.25, 0.2, 0.2, 0.15), Column(0.25, 0.2, 0.25, 0.15, 0.15), Column(0.2, 0.25, 0.2, 0.15, 0.2) }.Zip([0.55, 0.8, 0.65, 1.0], (parts, height) => new TokenBar(Phrase.Of("Example"), height) { Parts = parts }).ToList();
        Apps.ItemsSource = Enum.GetValues<Provider>().Select(p => new AppSquare(p)).ToList();
        ModelFollower.Follow(this, model => model.PropertyChanged += Changed, model => model.PropertyChanged -= Changed, ShowLimits);
    }

    private static List<(Provider, double)> Column(params double[] shares) => [.. Enum.GetValues<Provider>().Zip(shares)];

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowLimits();

    /// Made by the same code as the real ones, so that they never say something else.
    private void ShowLimits()
    {
        if (DataContext is not MainModel model || Limits.ItemsSource is IReadOnlyList<LimitRow> old && old.SequenceEqual(model.ExampleLimits)) return;
        Limits.ItemsSource = model.ExampleLimits;
    }

    private void ShowAccents()
    {
        if (AccentChoice is null) return;
        var isDark = AppColours.IsDark((GetValue(InkProperty) as SolidColorBrush)?.Color);
        AccentChoice.ItemsSource = Enum.GetValues<Accent>().Select(a => new AccentLine(a, MainModel.NameOf(a), new SolidColorBrush(AccentColours.Shown(a, isDark)))).ToList();
        AccentChoice.GetBindingExpression(System.Windows.Controls.Primitives.Selector.SelectedValueProperty)?.UpdateTarget();
    }
}
