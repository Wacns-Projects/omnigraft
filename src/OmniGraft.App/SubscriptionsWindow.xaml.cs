using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The person's own list of plans and when they renew. Nothing in it is read from a service.</summary>
internal partial class SubscriptionsWindow : Window
{
    private readonly MainModel model;
    /// What came of the last change of a line, shown beside its buttons.
    private (Guid Id, string Text) answer;
    /// The line and button the keyboard goes back to once this window is in use. An ID that isn't listed stands for Add.
    private (Guid Id, string Button)? place;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }
    /// Gives the name it was saved under, or null.
    internal Func<Subscription?, string?> OpenDialog { get; set; }

    public SubscriptionsWindow(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        MinWidth = Math.Min(Math.Max(360, 240 * TextSize.Scale), SystemParameters.WorkArea.Width);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(680 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Confirm = text => MessageBox.Show(this, text, "Remove subscription", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        OpenDialog = one =>
        {
            var dialog = new SubscriptionDialog(this, model, one);
            dialog.ShowDialog();
            return dialog.Saved;
        };
        ShowList();
        model.UsageShown += ShowList;
        Closed += (_, _) => model.UsageShown -= ShowList;
        // The file may have been put right meanwhile, and an account renamed.
        Activated += async (_, _) => { ShowList(); FindPlace(); await model.LoadSubscriptionsAsync(); };
        Loaded += (_, _) => AddButton.Focus();
    }

    private void ShowList()
    {
        var (list, today, broken) = (model.Subscriptions, model.Today, model.SubscriptionsProblem);
        AddButton.IsEnabled = broken.Length == 0;
        (ProblemText.Visibility, Known.Visibility) = broken.Length > 0 ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        if (ProblemText.Text != broken)
        {
            ProblemText.Text = broken;
            if (broken.Length > 0) MainWindow.Announce(ProblemText);
        }
        Total.Text = string.Join("\n", SubscriptionText.Totals(list));
        Total.Visibility = Total.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Intro.Text = (list.Count == 0 ? "Nothing here yet. Add a plan you pay for to see when it renews. " : "") + "OmniGraft shows only what you type here. It doesn’t check it with any service.";
        var lines = SubscriptionText.Lines(list, today, AccountOf, s => s.Id == answer.Id ? answer.Text : "").ToList();
        var months = SubscriptionText.Months(list, today).ToList();
        Year.Visibility = months.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // A screen reader would lose its place in lines that are made again.
        if (Months.ItemsSource is not List<MonthLine> before || !before.SequenceEqual(months)) Months.ItemsSource = months;
        if (List.ItemsSource is List<SubscriptionLine> old && old.SequenceEqual(lines)) return;
        // Or the one it is on its way to, when the lines change twice in a row.
        if (FocusManager.GetFocusedElement(this) is Button { DataContext: SubscriptionLine held } button) place = (held.Subscription.Id, button.Name);
        if (place is { } lost && lines.All(l => l.Subscription.Id != lost.Id))
        {
            // The next one takes the place of one that is gone, but nobody should remove it by pressing the same key again.
            var was = Math.Max(0, Find(lost.Id));
            place = (lines.Count == 0 ? Guid.Empty : lines[Math.Min(was, lines.Count - 1)].Subscription.Id, "EditButton");
        }
        List.ItemsSource = lines;
        FindPlace();
    }

    private string AccountOf(Subscription s) => model.RowOf(s)?.FullName ?? "";

    private int Find(Guid id) => List.ItemsSource is List<SubscriptionLine> lines ? lines.FindIndex(l => l.Subscription.Id == id) : -1;

    private T? Part<T>(Guid id, string name) where T : class
    {
        // A new line has no parts until it is laid out.
        List.UpdateLayout();
        return List.ItemContainerGenerator.ContainerFromIndex(Find(id)) is ContentPresenter { ContentTemplate: { } parts } line ? parts.FindName(name, line) as T : null;
    }

    private void FindPlace() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        // Taking the keyboard would bring this window in front of the one in use.
        if (place is not { } wanted || !IsActive) return;
        place = null;
        (Part<Button>(wanted.Id, wanted.Button) ?? AddButton).Focus();
    });

    private static Subscription One(object sender) => ((SubscriptionLine)((FrameworkElement)sender).DataContext).Subscription;

    private void Add(object sender, RoutedEventArgs e) => Open(null);
    private void Edit(object sender, RoutedEventArgs e) => Open(One(sender));

    private void Open(Subscription? one)
    {
        Say("");
        if (OpenDialog(one) is not { } saved) return;
        if (one is null) Say($"Added “{saved}”.");
        else Answer(one.Id, "Saved.");
    }

    private async void Remove(object sender, RoutedEventArgs e)
    {
        var one = One(sender);
        Say("");
        if (!Confirm($"Remove “{one.Name}” from your list?\n\nThis doesn’t cancel the subscription itself.")) return;
        if (await model.RemoveSubscriptionAsync(one) is { } problem) Answer(one.Id, problem);
        else Say($"Removed “{one.Name}”.");
    }

    private void Answer(Guid id, string text)
    {
        answer = (id, text);
        ShowList();
        if (Part<TextBlock>(id, "LineAnswer") is not { } line) return;
        line.BringIntoView();
        MainWindow.Announce(line);
    }

    private void Say(string text)
    {
        answer = default;
        ShowList();
        Status.Text = text;
        if (text.Length > 0) MainWindow.Announce(Status);
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
