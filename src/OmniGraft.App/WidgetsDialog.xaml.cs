using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// A corner of a screen, or none for where it was dragged to.
internal sealed record CornerChoice(ScreenNow? Screen, ScreenCorner Corner, string Value);

/// <summary>One widget in the list, with the places it can be put to without a mouse.</summary>
internal sealed class WidgetLine(DeskWidget widget, string name, IReadOnlyList<CornerChoice> corners, Func<CornerChoice, bool> put) : Observable
{
    private CornerChoice corner = corners[0];
    public string Id => widget.Id;
    public string Name => name;
    public string MoveName => Phrase.Of($"Place of the widget: {name}");
    public string RemoveName => Phrase.Of($"Remove the widget: {name}");
    public IReadOnlyList<CornerChoice> Corners => corners;
    public CornerChoice Corner { get => corner; set { if (value is not null && value != corner && (value.Screen is null || put(value))) corner = value; Changed(nameof(Corner)); } }
}

/// <summary>Adds, places and removes the widgets on the desktop. Every change is saved as it is made.</summary>
internal partial class WidgetsDialog : Window
{
    private readonly MainModel model;

    public WidgetsDialog(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        AccountBox.ItemsSource = MiniLimits.Shown(model).Select(r => new Choice<string>(MainModel.Key(r.Account), MiniLimits.NameOf(r))).ToList();
        KindBox.SelectedIndex = 0;
        AccountBox.SelectedIndex = 0;
        Fill();
        Loaded += (_, _) => KindBox.Focus();
    }

    private WidgetKind Kind => KindBox.SelectedValue is WidgetKind its ? its : WidgetKind.Accounts;

    private void Chosen(object sender, SelectionChangedEventArgs e)
    {
        if (sender == AccountBox && AccountBox.SelectedValue is string key && MiniLimits.RowOf(model, key) is { } row)
        {
            var was = LimitBox.SelectedValue;
            LimitBox.ItemsSource = row.AllLimits.Zip(row.Chosen, (shown, l) => new Choice<string>(l.Limit.Name, shown.Name)).ToList();
            LimitBox.SelectedValue = was;
            if (LimitBox.SelectedIndex < 0) LimitBox.SelectedIndex = 0;
        }
        AccountLine.Visibility = DeskWidget.NeedsAccount(Kind) ? Visibility.Visible : Visibility.Collapsed;
        LimitLine.Visibility = DeskWidget.NeedsLimit(Kind) ? Visibility.Visible : Visibility.Collapsed;
        State.Visibility = Visibility.Collapsed;
    }

    private void Fill()
    {
        var corners = Corners();
        var lines = model.DeskWidgets.Select(w => new WidgetLine(w, DeskWidgets.NameOf(w, model), corners, c => model.PutWidget?.Invoke(w.Id, c.Screen!, c.Corner) == true)).ToList();
        List.ItemsSource = lines;
        Card.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static IReadOnlyList<CornerChoice> Corners()
    {
        var screens = MainModel.Screens();
        var names = EdgePlace.Choices(screens);
        return
        [
            new(null, default, Phrase.Of("Where it is now")),
            .. from s in names
               let screen = s.Key is null ? screens[0] : EdgePlace.ScreenFor(screens, s.Key)
               from c in new (ScreenCorner Corner, string Name)[] { (ScreenCorner.TopLeft, Phrase.Of("Top left")), (ScreenCorner.TopRight, Phrase.Of("Top right")), (ScreenCorner.BottomLeft, Phrase.Of("Bottom left")), (ScreenCorner.BottomRight, Phrase.Of("Bottom right")) }
               select new CornerChoice(screen, c.Corner, screens.Count == 1 ? c.Name : $"{c.Name}{Phrase.Comma}{s.Value}"),
        ];
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        var made = new DeskWidget(Guid.NewGuid().ToString("N"), Kind, DeskWidget.NeedsAccount(Kind) ? AccountBox.SelectedValue as string ?? "" : "", DeskWidget.NeedsLimit(Kind) ? LimitBox.SelectedValue as string ?? "" : "");
        if (!made.IsUsable) { Say(DeskWidget.NeedsLimit(Kind) && made.Account.Length > 0 ? Phrase.Of("This account has no limit to show yet. Refresh its usage first.") : Phrase.Of("There is no account to show yet.")); return; }
        if (model.DeskWidgets.Any(w => (w.Kind, w.Account, w.Limit) == (made.Kind, made.Account, made.Limit))) { Say(Phrase.Of("This widget is on the desktop already.")); return; }
        if (model.DeskWidgets.Count >= DeskWidgets.Most) { Say(Phrase.Of($"There can be at most {DeskWidgets.Most} widgets.")); return; }
        model.DeskWidgets = [.. model.DeskWidgets, made];
        Fill();
        Say(Phrase.Of("Added. It is behind your other windows."));
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        var line = (WidgetLine)((FrameworkElement)sender).DataContext;
        model.DeskWidgets = [.. model.DeskWidgets.Where(w => w.Id != line.Id)];
        Fill();
        Say(Phrase.Of("Removed."));
        // Its own button is gone.
        AddButton.Focus();
    }

    private void Say(string text)
    {
        (State.Text, State.Visibility) = (text, Visibility.Visible);
        MainWindow.Announce(State);
    }

    /// For pictures. No widget comes on the desktop.
    internal static Window Example(MainModel model, string view)
    {
        var row = MiniLimits.Shown(model).First(r => r.AllLimits.Count > 1);
        DeskWidget Made(WidgetKind kind) => new($"{kind}", kind, DeskWidget.NeedsAccount(kind) ? MainModel.Key(row.Account) : "", DeskWidget.NeedsLimit(kind) ? row.Chosen[0].Limit.Name : "");
        if (view.Split('-') is [_, var one]) return new WidgetWindow(model, Made(Enum.Parse<WidgetKind>(one, ignoreCase: true)));
        model.Settings.DeskWidgets = [.. Enum.GetValues<WidgetKind>().Select(Made)];
        var dialog = new WidgetsDialog(model);
        dialog.KindBox.SelectedValue = WidgetKind.Figure;
        return dialog;
    }
}
