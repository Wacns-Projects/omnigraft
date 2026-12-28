using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One limit to choose. Every change is saved as it is made.</summary>
internal sealed class LimitLine(LimitChoice choice, Action changed, Action<LimitLine> pinned) : Observable
{
    public LimitChoice Choice { get; private set; } = choice;
    public string Name => Wording.LimitName(Choice.Name);
    public bool Shown { get => !Choice.Hidden; set { Choice = Choice with { Hidden = !value }; changed(); } }
    /// Handled here and not on a click, as a screen reader can switch it without one.
    public bool Pinned
    {
        get => Choice.Pinned;
        set
        {
            if (value == Pinned) return;
            Choice = Choice with { Pinned = value };
            pinned(this);
        }
    }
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
    /// For the colour beside the heading.
    public Provider Provider => Choice.App;
    public bool CanGoUp { get; private set; }
    public bool CanGoDown { get; private set; }
    public string ShowSpoken => Phrase.Of($"Show the {Name} limit of {Providers.Label(Choice.App)}");
    public string NameSpoken => Phrase.Of($"Name of the {Name} limit of {Providers.Label(Choice.App)}");
    public string PinSpoken => Phrase.Of($"Keep the {Name} limit of {Providers.Label(Choice.App)} at the top");
    public string UpSpoken => Phrase.Of($"Move the {Name} limit of {Providers.Label(Choice.App)} up");
    public string DownSpoken => Phrase.Of($"Move the {Name} limit of {Providers.Label(Choice.App)} down");

    public void Place(LimitLine? before, LimitLine? after)
    {
        // Pinned ones stay above the others, as in the list.
        CanGoUp = before?.Choice.App == Choice.App && before.Pinned == Pinned;
        CanGoDown = after?.Choice.App == Choice.App && after.Pinned == Pinned;
        Heading = before?.Choice.App == Choice.App ? "" : Providers.Label(Choice.App);
        Changed("");
    }
}

/// <summary>Hides, pins, renames and orders the limits of each app.</summary>
internal partial class LimitsDialog : Window
{
    private readonly MainModel model;
    private readonly System.Collections.ObjectModel.ObservableCollection<LimitLine> lines;

    public LimitsDialog(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        List.ItemsSource = lines = new(model.LimitChoices().Select(c => new LimitLine(c, Save, Pin)));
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
        MovedLine.FocusArrow(List, at + by, up: by < 0);
    }

    /// Below the other pinned ones of its app, whether it joins or leaves them.
    private void Pin(LimitLine line)
    {
        var app = lines.Where(l => l.Choice.App == line.Choice.App).ToList();
        var to = lines.IndexOf(app[0]) + app.Count(l => l != line && l.Pinned);
        lines.Move(lines.IndexOf(line), to);
        Place();
        Save();
        MovedLine.Focus(List, to, "PinButton");
    }

    /// Enter and Escape close the window without leaving the box, which would lose the name in it.
    protected override void OnClosing(CancelEventArgs e)
    {
        (FocusManager.GetFocusedElement(this) as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        base.OnClosing(e);
    }
}
