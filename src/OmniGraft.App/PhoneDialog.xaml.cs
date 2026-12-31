using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// One device that may see the limits.
internal sealed class PhoneRow(Phone its, DateTimeOffset now)
{
    public Phone Its => its;
    public string Name => its.Name;
    public string When => Phrase.Of($"Added {PlannedText.At(its.Added, now)}, last seen {PlannedText.At(its.Seen, now)}");
    public string RemoveName => Phrase.Of($"Remove {its.Name}, added {PlannedText.At(its.Added, now)}");
}

/// <summary>Lets the person's own devices see the limits, and shows which ones do.</summary>
internal partial class PhoneDialog : Window
{
    private readonly MainModel model;

    public PhoneDialog(Window? owner, MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(480 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        PageSwitch.IsChecked = model.PhonePage;
        model.PhoneAdded += HasNew;
        // A link that nobody sees any more adds nothing.
        Closed += (_, _) => { model.PhoneAdded -= HasNew; model.EndInvitation(); };
        Loaded += async (_, _) => { if (model.PhoneProblem.Length > 0) Say(model.PhoneProblem); await ShowAsync(); };
    }

    private async void HasNew()
    {
        await FillAsync();
        (CodeBack.Visibility, LinkBox.Visibility) = (Visibility.Collapsed, Visibility.Collapsed);
        AddNote.Text = Phrase.Of("The device was added. For another one, make a new link.");
    }

    private async Task ShowAsync()
    {
        AddPart.Visibility = model.PhonePage ? Visibility.Visible : Visibility.Collapsed;
        await FillAsync();
        if (model.PhonePage) await InviteAsync();
    }

    private async Task FillAsync()
    {
        try
        {
            var now = model.TimeNow;
            var all = (await model.PhonesAsync()).Select(p => new PhoneRow(p, now)).ToList();
            List.ItemsSource = all;
            DevicePart.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("The list of devices couldn’t be read."))); }
    }

    private async Task InviteAsync()
    {
        string? link = null;
        try { link = await model.InvitePhoneAsync(); }
        catch (Exception e) { Say(Problem.Describe(e, Phrase.Of("No link could be made."))); }
        CodeBack.Visibility = LinkBox.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
        AddNote.Text = link is null ? Phrase.Of("This PC is in no home network now, so no other device can reach it.")
            : Phrase.Of("Point the camera of your phone at the code, or open the link there. The phone has to be in the same network. The link adds one device and works for ten minutes.");
        if (link is null) return;
        LinkBox.Text = link;
        Code.Source = Drawn(QrCode.Of(link));
    }

    /// Black on white in dark mode too, as not every camera reads it the other way round.
    private static DrawingImage Drawn(bool[,] dots)
    {
        var all = new GeometryGroup();
        for (var x = 0; x < QrCode.Size; x++)
            for (var y = 0; y < QrCode.Size; y++)
                if (dots[x, y]) all.Children.Add(new RectangleGeometry(new(x, y, 1, 1)));
        all.Freeze();
        var its = new DrawingImage(new GeometryDrawing(Brushes.Black, null, all));
        its.Freeze();
        return its;
    }

    private async void Switched(object sender, RoutedEventArgs e) => await SwitchAsync(PageSwitch.IsChecked == true);

    internal async Task SwitchAsync(bool on)
    {
        ProblemText.Text = "";
        if (on && !RiskDialog.Accepts(this, model, Risk.Phone)) { PageSwitch.IsChecked = false; return; }
        PageSwitch.IsEnabled = false;
        var problem = await model.TurnPhonePageAsync(on);
        PageSwitch.IsEnabled = true;
        PageSwitch.IsChecked = model.PhonePage;
        if (problem is not null) Say(problem);
        await ShowAsync();
    }

    private async void AgainClick(object sender, RoutedEventArgs e) => await InviteAsync();

    private async void RemoveClick(object sender, RoutedEventArgs e)
    {
        var row = (PhoneRow)((FrameworkElement)sender).DataContext;
        if (!QuestionBox.Asks(this, Phrase.Of($"Remove {row.Name}? It no longer sees your limits, until you add it again."))) return;
        if (await model.RemovePhoneAsync(row.Its) is { } problem) Say(problem);
        await FillAsync();
    }

    private void Say(string problem)
    {
        ProblemText.Text = problem;
        MainWindow.Announce(ProblemText);
    }
}
