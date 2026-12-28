using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A font in the list, under its heading.</summary>
internal sealed record FontLine(string Name, string Text, string Group)
{
    public override string ToString() => Text;
}

/// <summary>The font of the windows and the room of its lines, with an example.</summary>
internal partial class FontBox : UserControl
{
    private static string Suggested => Phrase.Of("Suggested");
    private static string Others => Phrase.Of("Others on this PC");
    /// Replaced by tests.
    internal static Func<IReadOnlyList<string>> Find = AppFont.Installed;
    internal static Task<IReadOnlyList<string>>? looking;
    private IReadOnlyList<string> installed = [];

    public FontBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        Show();
        DataContextChanged += (_, _) => Show();
        // Not before somebody comes here, and once is enough.
        Loaded += async (_, _) => { if (installed.Count == 0) await LookAsync(); };
        // Everything moves as the letters and lines change.
        foreach (var choice in new[] { FontChoice, SpaceChoice })
            choice.SelectionChanged += (_, _) => { if (choice.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => choice.BringIntoView()); };
    }

    private async Task LookAsync()
    {
        var its = looking ??= Task.Run(Find);
        try { installed = await its; }
        // The suggested ones are there, and the others are looked for again when somebody comes back.
        catch (Exception) { if (looking == its) looking = null; return; }
        Show();
    }

    private void Show()
    {
        List<FontLine> lines = [new("", Phrase.Of($"{AppFont.Usual.Source}, the original"), Suggested), .. AppFont.Suggested.Where(AppFont.IsHere).Select(f => new FontLine(f, f, Suggested))];
        // The one that was chosen is there before the others are.
        var chosen = (DataContext as MainModel)?.Font ?? "";
        lines.AddRange(installed.Append(chosen).Where(f => f != AppFont.Usual.Source && lines.All(l => l.Name != f)).Distinct().Select(f => new FontLine(f, f, Others)));
        var view = new ListCollectionView(lines);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FontLine.Group)));
        FontChoice.ItemsSource = view;
        FontChoice.GetBindingExpression(System.Windows.Controls.Primitives.Selector.SelectedValueProperty)?.UpdateTarget();
    }

    private void PutBack(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainModel model) return;
        // The button turns off, and the keyboard would be nowhere.
        if (BackButton.IsKeyboardFocused) FontChoice.Focus();
        model.PutTextBack();
    }
}
