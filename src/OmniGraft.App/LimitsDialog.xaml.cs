using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One limit to choose. Every change is saved as it is made.</summary>
internal sealed class LimitLine(LimitChoice choice, Action changed) : Observable
{
    public LimitChoice Choice { get; private set; } = choice;
    public string Name => Wording.Capital(Choice.Name);
    public bool Shown { get => !Choice.Hidden; set { Choice = Choice with { Hidden = !value }; changed(); } }
    /// The service's own name when the person gives none.
    public string Label
    {
        get => Choice.Label.Length > 0 ? Choice.Label : Name;
        set
        {
            var label = value.Trim();
            Choice = Choice with { Label = label == Name ? "" : label };
            Changed();
            changed();
        }
    }
    public string Heading { get; private set; } = "";
    public bool CanGoUp { get; private set; }
    public bool CanGoDown { get; private set; }
    public string ShowSpoken => $"Show the {Name} limit of {Providers.Label(Choice.App)}";
    public string NameSpoken => $"Name of the {Name} limit of {Providers.Label(Choice.App)}";
    public string UpSpoken => $"Move {Name} up";
    public string DownSpoken => $"Move {Name} down";

    public void Place(LimitLine? before, LimitLine? after)
    {
        CanGoUp = before?.Choice.App == Choice.App;
        CanGoDown = after?.Choice.App == Choice.App;
        Heading = CanGoUp ? "" : Providers.Label(Choice.App);
        Changed("");
    }
}

/// <summary>Hides, renames and orders the limits of each app.</summary>
internal partial class LimitsDialog : Window
{
    private readonly MainModel model;
    private readonly System.Collections.ObjectModel.ObservableCollection<LimitLine> lines;

    public LimitsDialog(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(500 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        List.ItemsSource = lines = new(model.LimitChoices().Select(c => new LimitLine(c, Save)));
        Nothing.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Place();
    }

    private void Save() => model.SaveLimitChoices(lines.Select(l => l.Choice));

    private void Place()
    {
        for (var i = 0; i < lines.Count; i++) lines[i].Place(i > 0 ? lines[i - 1] : null, i < lines.Count - 1 ? lines[i + 1] : null);
    }

    private void Up(object sender, RoutedEventArgs e) => Move(sender, -1);
    private void Down(object sender, RoutedEventArgs e) => Move(sender, 1);

    private void Move(object sender, int by)
    {
        var at = lines.IndexOf((LimitLine)((FrameworkElement)sender).DataContext);
        lines.Move(at, at + by);
        Place();
        Save();
        // At either end the arrow just pressed turns off and would take the keyboard's place in the window with it.
        var up = by < 0;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (List.ItemContainerGenerator.ContainerFromIndex(at + by) is not ContentPresenter { ContentTemplate: { } parts } row) return;
            var (same, other) = up ? ("UpButton", "DownButton") : ("DownButton", "UpButton");
            (parts.FindName(same, row) is Button { IsEnabled: true } pressed ? pressed : parts.FindName(other, row) as Button)?.Focus();
        });
    }

    /// Enter and Escape close the window without leaving the box, which would lose the name in it.
    protected override void OnClosing(CancelEventArgs e)
    {
        (FocusManager.GetFocusedElement(this) as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        base.OnClosing(e);
    }
}
