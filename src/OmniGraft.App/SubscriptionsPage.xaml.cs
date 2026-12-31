using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The person's own list of plans and when they renew. Nothing in it is read from a service.</summary>
internal partial class SubscriptionsPage : AppPage
{
    private readonly MainModel model;
    /// What came of the last change of a line, shown beside its buttons.
    private (Guid Id, string Text) answer;
    /// The line and button the keyboard goes back to once this window is in use. An ID that isn't listed stands for Add.
    private (Guid Id, string Button)? place;
    /// What the columns were made from.
    private (IReadOnlyList<Subscription> List, DateOnly Day, int Across)? drawn;

    /// Too narrow for the date and the price beside the name.
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(SubscriptionsPage));
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }
    /// How many months stand side by side.
    public static readonly DependencyProperty AcrossProperty = DependencyProperty.Register(nameof(Across), typeof(int), typeof(SubscriptionsPage), new(12));
    public int Across { get => (int)GetValue(AcrossProperty); set => SetValue(AcrossProperty, value); }

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }
    /// Gives the name it was saved under, or null.
    internal Func<Subscription?, string?> OpenDialog { get; set; }

    public SubscriptionsPage(MainModel model)
    {
        this.model = model;
        (Title, Wanted, Least) = (Phrase.Of("Subscriptions"), new(860, 760), new(360, 320));
        InitializeComponent();
        Languages.Dress(this);
        Confirm = text => QuestionBox.Asks(Host, text, Phrase.Of("Remove subscription"), MessageBoxImage.Question);
        OpenDialog = one =>
        {
            if (one is not null && !HiddenNames.MayShowReal(Host)) return null;
            var dialog = new SubscriptionDialog(Host, model, one);
            dialog.ShowDialog();
            return dialog.Saved;
        };
        ShowList();
        SizeChanged += (_, _) => Fit();
        // What came of a change is old by the next visit. The lines are made again then.
        IsVisibleChanged += (_, _) => { if (!IsVisible) (answer, Status.Text, AgainAnswer.Text) = (default, "", ""); };
        model.UsageShown += ShowList;
        Closed += (_, _) => model.UsageShown -= ShowList;
        // The file may have been put right meanwhile, and an account renamed.
        Activated += async (_, _) => { ShowList(); FindPlace(); await model.Subscriptions.LoadAsync(); };
    }

    public override void TakeKeyboard() => AddButton.Focus();

    private const string MonthForm = "yyyy-MM";
    private static string Written(MonthColumn column) => column.Month.ToString(MonthForm, System.Globalization.CultureInfo.InvariantCulture);
    internal override LeftPage? Noted() => new() { Chosen = Months.SelectedItem is MonthColumn month ? Written(month) : "", Scrolled = Scroller.VerticalOffset };

    protected override async Task PutBackAsync(LeftPage left)
    {
        if (!IsTouched && Months.Items.OfType<MonthColumn>().FirstOrDefault(m => Written(m) == left.Chosen) is { } month) Months.SelectedItem = month;
        await ScrollBackAsync(() => Scroller, left.Scrolled);
    }

    /// Prices are written in another form.
    public override void TimesChanged() => NamesChanged();
    public override void NamesChanged()
    {
        (drawn, renamed, answer, Status.Text) = (null, true, default, "");
        ShowList();
    }
    /// The same list, but with other names.
    private bool renamed;

    private void ShowList()
    {
        var (list, today, broken) = (model.Subscriptions.All, model.Today, model.Subscriptions.Problem);
        AddButton.IsEnabled = broken.Length == 0;
        (Broken.Visibility, Scroller.Visibility) = broken.Length > 0 ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        if (ProblemText.Text != broken)
        {
            (ProblemText.Text, AgainAnswer.Text) = (broken, "");
            if (broken.Length > 0) MainWindow.Announce(ProblemText);
        }
        ShowFigures(list, today);
        ShowMonths(list, today);
        var lines = SubscriptionText.Grouped(list, today, model.Settings.AppOrder, model.AccountOf, AppOf, s => s.Id == answer.Id ? answer.Text : "", s => RowOf(s)?.Colour, s => RowOf(s)?.Picture).ToList();
        // A screen reader would lose its place in lines that are made again.
        if (!renamed && List.ItemsSource is List<SubscriptionLine> old && old.SequenceEqual(lines)) return;
        renamed = false;
        // Or the one it is on its way to, when the lines change twice in a row.
        if (Held is Button { DataContext: SubscriptionLine held } button) place = (held.Subscription.Id, button.Name);
        if (place is { } lost && lines.All(l => l.Subscription.Id != lost.Id))
        {
            // The next one takes the place of one that is gone, but nobody should remove it by pressing the same key again.
            var was = Math.Max(0, Find(lost.Id));
            place = (lines.Count == 0 ? Guid.Empty : lines[Math.Min(was, lines.Count - 1)].Subscription.Id, "EditButton");
        }
        List.ItemsSource = lines;
        FindPlace();
    }

    private void ShowFigures(IReadOnlyList<Subscription> list, DateOnly today)
    {
        (Nothing.Visibility, Figures.Visibility) = list.Count == 0 ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        Intro.TextAlignment = list.Count == 0 ? TextAlignment.Center : TextAlignment.Left;
        Intro.Text = (list.Count == 0 ? Phrase.Of("Add a plan you pay for to see when it renews.") + " " : "") + Phrase.Of("OmniGraft shows only what you type here. It doesn’t check it with any service.");
        var costs = SubscriptionText.Costs(list);
        if (Costs.ItemsSource is not IReadOnlyList<CostFigure> before || !before.SequenceEqual(costs)) Costs.ItemsSource = costs;
        CostNone.Visibility = costs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CostNone.Text = list.Any(s => s.Renews) ? Phrase.Of("Unknown", "a price") : Phrase.Of("None", "a price");
        CostNote.Text = SubscriptionText.CostNote(list);
        (NextDay.Text, NextFor.Text) = SubscriptionText.Next(list, today);
        (PlanCount.Text, PlanKinds.Text) = (Numbers.Count(list.Count), SubscriptionText.Kinds(list, today));
    }

    private void ShowMonths(IReadOnlyList<Subscription> list, DateOnly today)
    {
        // In two rows when they would be too narrow to hit.
        var count = Math.Max(1, SubscriptionText.Columns(list, today, 1).Count);
        Across = ActualWidth is > 0 and < 560 ? (count + 1) / 2 : count;
        // The chosen month and the keyboard stay where they are while nothing changes.
        if (drawn is { } old && old.Day == today && old.Across == Across && old.List.SequenceEqual(list)) return;
        drawn = (list, today, Across);
        var (chosen, held) = ((Months.SelectedItem as MonthColumn)?.Month, Months.IsKeyboardFocusWithin);
        var columns = SubscriptionText.Columns(list, today, Across);
        Year.Visibility = columns.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MarkNote.Visibility = columns.Any(c => c.IsMarked) ? Visibility.Visible : Visibility.Collapsed;
        Months.ItemsSource = columns;
        Months.SelectedItem = columns.FirstOrDefault(c => c.Month == chosen) ?? columns.FirstOrDefault(c => c.Payments.Count > 0);
        if (!held || Months.SelectedIndex < 0) return;
        Months.UpdateLayout();
        (Months.ItemContainerGenerator.ContainerFromIndex(Months.SelectedIndex) as ListBoxItem)?.Focus();
    }

    private void MonthChosen(object sender, SelectionChangedEventArgs e)
    {
        if (Months.SelectedItem is not MonthColumn month) return;
        (MonthName.Text, MonthSums.Text, Payments.ItemsSource) = (month.Name, month.Sums, month.Payments);
        MonthEmpty.Visibility = month.Payments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Fit()
    {
        IsNarrow = ActualWidth < 660;
        var isSmall = ActualWidth < 560;
        (SecondColumn.Width, ThirdColumn.Width) = (new(isSmall ? 0 : 1, GridUnitType.Star), isSmall ? new(0.6, GridUnitType.Star) : GridLength.Auto);
        Grid.SetColumnSpan(CostPart, isSmall ? 3 : 1);
        foreach (var (part, column) in new[] { (NextPart, isSmall ? 0 : 1), (CountPart, 2) })
        {
            Grid.SetRow(part, isSmall ? 1 : 0);
            Grid.SetColumn(part, column);
            part.Margin = new(0, isSmall ? 16 : 0, part == NextPart ? 24 : 0, 0);
        }
        // A line of its own when it would push the title away.
        var below = ActualWidth < 620;
        (int row, int first, int span) = below ? (1, 0, 3) : (0, 1, 1);
        Grid.SetRow(Status, row);
        Grid.SetColumn(Status, first);
        Grid.SetColumnSpan(Status, span);
        (Status.HorizontalAlignment, Status.TextAlignment) = below ? (HorizontalAlignment.Left, TextAlignment.Left) : (HorizontalAlignment.Right, TextAlignment.Right);
        (Status.Margin, Status.MaxHeight) = below ? (new Thickness(0, 4, 0, 0), double.PositiveInfinity) : (new Thickness(16, 4, 12, 0), 34.0);
        ShowMonths(model.Subscriptions.All, model.Today);
    }

    /// Also of an account without a row, whose app has only its command here.
    private (Provider? App, string Letter) AppOf(Subscription one)
    {
        if (model.AccountOf(one).Length == 0) return (null, AccountMark.First(HiddenNames.Own(one.Name)));
        if (model.AllRows.FirstOrDefault(r => MainModel.LinkTo(r) == one.Account) is { } row) return (row.Provider, row.Letter);
        return (Enum.GetValues<Provider>().First(p => MainModel.Key(Account.Default(p)) == one.Account!.Key), "D");
    }

    private AccountRow? RowOf(Subscription one) => model.AllRows.FirstOrDefault(r => MainModel.LinkTo(r) == one.Account);

    private async void TryAgain(object sender, RoutedEventArgs e)
    {
        await model.Subscriptions.LoadAsync();
        if (model.Subscriptions.Problem.Length == 0) { AddButton.Focus(); return; }
        AgainAnswer.Text = Phrase.Of("It still can’t be read.");
        MainWindow.Announce(AgainAnswer);
    }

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
        if (one is null) Say(Phrase.Of($"Added “{HiddenNames.Own(saved)}”."));
        else Answer(one.Id, Phrase.Of("Saved."));
    }

    private async void Remove(object sender, RoutedEventArgs e)
    {
        var one = One(sender);
        Say("");
        if (HiddenNames.Has(one.Name) && !HiddenNames.MayShowReal(Host) || !Confirm(Phrase.Of($"Remove “{one.Name}” from your list?") + "\n\n" + Phrase.Of("This doesn’t cancel the subscription itself."))) return;
        if (await model.Subscriptions.RemoveAsync(one) is { } problem) Answer(one.Id, problem);
        else Say(Phrase.Of($"Removed “{HiddenNames.Own(one.Name)}”."));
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

}
