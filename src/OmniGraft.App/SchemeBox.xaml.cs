using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A colour scheme in the list, with its background and accent in the look there is now.</summary>
internal sealed record SchemeLine(Scheme Key, string Value, Brush Page, Brush Accent)
{
    public override string ToString() => Value;
}

/// <summary>Colour schemes, colours of the person's own, and the files that hold them.</summary>
internal partial class SchemeBox : UserControl
{
    /// Text has another colour as soon as the look turns light or dark, whoever turned it.
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(SchemeBox), new(null, (box, _) => ((SchemeBox)box).ShowSchemes()));
    private (bool, Accent, string, string)? shown;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<Color, Color?> AskColour { get; set; }
    internal Func<string?> AskWhere { get; set; }
    internal Func<string?> AskForFile { get; set; }

    public SchemeBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        var owner = () => Window.GetWindow(this);
        AskColour = now =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(now.R, now.G, now.B) };
            return dialog.ShowDialog(new Above(new WindowInteropHelper(owner()).Handle)) == System.Windows.Forms.DialogResult.OK ? Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B) : null;
        };
        AskWhere = () => new Microsoft.Win32.SaveFileDialog { Title = Phrase.Of("Save a theme file"), Filter = ThemeFile.Filter, DefaultExt = ThemeFile.Ending, FileName = Phrase.Of("My colours") } is var dialog && dialog.ShowDialog(owner()) == true ? dialog.FileName : null;
        AskForFile = () => new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Open a theme file"), Filter = ThemeFile.Filter } is var dialog && dialog.ShowDialog(owner()) == true ? dialog.FileName : null;
        SetResourceReference(InkProperty, "TextFillColorPrimaryBrush");
        ModelFollower.Follow(this, model => model.PropertyChanged += Changed, model => model.PropertyChanged -= Changed, ShowSchemes);
    }

    private sealed class Above(nint window) : System.Windows.Forms.IWin32Window { public nint Handle => window; }

    private MainModel Model => (MainModel)DataContext;
    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowSchemes();

    private void ShowSchemes()
    {
        if (DataContext is not MainModel model) return;
        var isDark = AppColours.IsDark((GetValue(InkProperty) as SolidColorBrush)?.Color);
        // Own colours are shown in the list too.
        var now = (isDark, model.Accent, model.OwnPage, model.OwnAccent);
        if (shown == now) return;
        shown = now;
        SchemeChoice.ItemsSource = MainModel.Schemes.Select(s =>
        {
            var look = Schemes.Of(s.Key, model.Accent, model.OwnPage, model.OwnAccent);
            return new SchemeLine(s.Key, s.Value, AppColours.Fixed(look.Page(isDark) ?? Shade.UsualPage(isDark)),
                AppColours.Fixed(look.Accent is { } its ? isDark ? its.Dark : its.Light : AccentColours.Shown(Accent.Windows, isDark)));
        }).ToList();
        SchemeChoice.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateTarget();
    }

    private void Typed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ((TextBox)sender).GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private void ChoosePage(object sender, RoutedEventArgs e)
    {
        if (AskColour(Shade.Read(Model.OwnPage) ?? Shade.UsualPage(false)) is { } its) Model.OwnPage = Shade.Write(its);
    }
    private void ChooseAccent(object sender, RoutedEventArgs e)
    {
        if (AskColour(Shade.Read(Model.OwnAccent) ?? SystemColors.AccentColor) is { } its) Model.OwnAccent = Shade.Write(its);
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (AskWhere() is not { } file) return;
        await Model.SaveThemeAsync(file);
        Tell(this, FileText);
    }
    private async void Open(object sender, RoutedEventArgs e)
    {
        if (AskForFile() is not { } file) return;
        await Model.OpenThemeAsync(file);
        Tell(this, FileText);
    }

    private void PutBack(object sender, RoutedEventArgs e)
    {
        // The button goes, and the keyboard would be nowhere.
        OpenButton.Focus();
        Model.PutThemeBack();
        Tell(this, FileText);
    }

    /// Reads out what came of a button, and shows it when it stands below what can be seen.
    internal static void Tell(FrameworkElement box, TextBlock text)
    {
        if (text.Text.Length == 0 || !box.IsVisible) return;
        MainWindow.Announce(text);
        _ = box.Dispatcher.InvokeAsync(text.BringIntoView, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
