using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>The setup guide above the accounts. It follows what the apps say, so nobody ticks anything.</summary>
internal partial class GuideBox : UserControl
{
    private MainModel? model;
    private IReadOnlyList<GuideStep> shown = [];
    private bool waits;

    internal event Action? Adds, Imports, Left;

    public GuideBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        DataContextChanged += (_, _) => Follow();
        IsVisibleChanged += (_, _) => Look();
    }

    private void Follow()
    {
        if (model is not null || DataContext is not MainModel its) return;
        model = its;
        its.PropertyChanged += (_, _) => LookSoon();
        its.UsageShown += LookSoon;
        its.Polled += LookSoon;
        Look();
    }

    /// Many things change together.
    private void LookSoon()
    {
        if (waits || !IsVisible) return;
        waits = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { waits = false; Look(); });
    }

    private void Look()
    {
        if (model is not { ShowsGuide: true }) return;
        var steps = model.GuideSteps();
        // The same steps stay as they are, or the keyboard would leave them each time the accounts are looked at.
        if (steps.SequenceEqual(shown)) return;
        var had = Steps.IsKeyboardFocusWithin ? Keyboard.FocusedElement as Button : null;
        var at = had is null ? null : StepOf(had).Key;
        shown = steps;
        Steps.ItemsSource = steps;
        var progress = MainModel.GuideProgress(steps);
        if (ProgressText.Text != progress)
        {
            var isFirst = ProgressText.Text.Length == 0;
            ProgressText.Text = progress;
            if (!isFirst && IsVisible) MainWindow.Tell(ProgressText, progress);
        }
        HelpButton.Visibility = progress == MainModel.Ready ? Visibility.Visible : Visibility.Collapsed;
        if (had is null) return;
        UpdateLayout();
        // On the same button of the same step, or Enter would do something else than a moment ago.
        if (!(ButtonOf(at!, had.Name) is { IsVisible: true } same && same.Focus())) TakeKeyboard();
    }

    private Button? ButtonOf(string step, string name) => shown.ToList().FindIndex(s => s.Key == step) is >= 0 and var at
        && Steps.ItemContainerGenerator.ContainerFromIndex(at) is ContentPresenter place ? Steps.ItemTemplate.FindName(name, place) as Button : null;

    /// At the step to do next, or at the way out.
    internal void TakeKeyboard()
    {
        if (!Steps.MoveFocus(new(FocusNavigationDirection.First)) || !Steps.IsKeyboardFocusWithin) AppPage.GiveKeyboard(CloseButton);
    }

    private static GuideStep StepOf(object sender) => (GuideStep)((FrameworkElement)sender).DataContext;

    private async void Do(object sender, RoutedEventArgs e)
    {
        var step = StepOf(sender);
        if (step.Key == MainModel.AddKey) Adds?.Invoke();
        else if (await model!.DoStepAsync(step) is { Length: > 0 } answer) MainWindow.Tell(Steps, answer);
    }

    private void DoOther(object sender, RoutedEventArgs e) => Imports?.Invoke();

    private void ShowHelp(object sender, RoutedEventArgs e) => model!.GoToHelp?.Invoke();

    private void Leave(object sender, RoutedEventArgs e)
    {
        model!.SwitchGuide(false);
        Left?.Invoke();
    }
}
