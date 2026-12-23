using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>Tokens and their estimated price, from the records on this PC.</summary>
internal partial class TokensWindow : Window
{
    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(TokensWindow));

    private readonly TokensModel model;
    /// The chat that was opened, or whose link has the keyboard.
    private string chat = "";
    /// The keyboard's place went while another window was in use.
    private bool lost;
    /// The button that had the keyboard when a count turned it off.
    private Button? waiting;

    /// The main window has the list, and opens it only once.
    public Action OpenSubscriptions { get; init; } = () => { };

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }

    public TokensWindow(TokensModel model)
    {
        Confirm = text => MessageBox.Show(this, text, "Erase counts", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        DataContext = this.model = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        // Narrower than this, the figures would be cut off.
        MinWidth = Math.Min(Math.Max(460, 290 * TextSize.Scale), SystemParameters.WorkArea.Width);
        Width = Math.Min(720 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MinHeight = Math.Min(Math.Max(360, 240 * TextSize.Scale), SystemParameters.WorkArea.Height);
        Height = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        foreach (var box in new[] { FirstDay, LastDay })
        {
            box.DateValidationError += (_, e) => model.RefuseDate(e.Text);
            // The box says nothing when the day it already has is typed. After a refusal it puts that day back itself.
            box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, e) =>
            {
                if (e.OriginalSource is DatePickerTextBox inside && inside.Text != box.SelectedDate?.ToString("d", Wording.Dates)) model.ForgetRefused();
            }));
            // The calendar takes the scale from here, but its popup cuts off what has no room above or below the box.
            box.CalendarOpened += (_, _) =>
            {
                if (box.Template.FindName("PART_Popup", box) is not Popup { Child: FrameworkElement calendar }) return;
                var room = calendar.DesiredSize.Height;
                calendar.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
                var part = Math.Min(1, room / calendar.DesiredSize.Height);
                calendar.LayoutTransform = new ScaleTransform(part, part);
            };
            // There may be more room the next time.
            box.CalendarClosed += (_, _) => { if (box.Template.FindName("PART_Popup", box) is Popup { Child: FrameworkElement calendar }) calendar.LayoutTransform = Transform.Identity; };
            // The Escape that puts the calendar away would close the window as well.
            var open = false;
            box.PreviewKeyDown += (_, _) => open = box.IsDropDownOpen;
            box.KeyDown += (_, e) => e.Handled |= open && e.Key == Key.Escape;
            // The keyboard is on the box inside, so that needs the name for a screen reader.
            box.Loaded += (_, _) => { if (box.Template.FindName("PART_TextBox", box) is DatePickerTextBox inside) AutomationProperties.SetName(inside, AutomationProperties.GetName(box)); };
        }
        Loaded += async (_, _) => await model.CountAsync();
        Activated += async (_, _) => await model.LookAgainAsync();
        // A limit can be read or reset while the window stays in front.
        var minute = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        minute.Tick += async (_, _) => await model.LookAgainAsync();
        minute.Start();
        SizeChanged += (_, _) => IsNarrow = ActualWidth / TextSize.Scale < 520;
        model.PropertyChanged += (_, e) =>
        {
            // A box that was emptied keeps its day, but would go on showing nothing.
            if (e.PropertyName is nameof(TokensModel.OwnFrom) or nameof(TokensModel.OwnTo)) Dispatcher.BeginInvoke(() =>
            {
                foreach (var box in new[] { FirstDay, LastDay }) if (box.Text.Length == 0 && box.SelectedDate is { } day) box.Text = day.ToString("d", Wording.Dates);
            });
        };
        // New lines, and opening or closing a chat, would take the keyboard's place in the window with them.
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not "" || FocusManager.GetFocusedElement(this) is not { } held) return;
            var place = Holder(held);
            if (held is Hyperlink or CheckBox || held == BackButton) Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (place is not { IsVisible: false }) return;
                // Taking the keyboard would bring this window in front of the one in use.
                if (!IsActive) lost = true;
                else if (held is not CheckBox || !FilterButton.Focus()) FindPlace();
            });
        };
        // A count can begin by itself, and a button that is off loses the keyboard.
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not "") return;
            if (!model.CanCount) { if (FocusManager.GetFocusedElement(this) == RefreshButton) waiting = RefreshButton; }
            else if (waiting is not null) Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (waiting is null || !model.CanCount) return;
                // A place chosen meanwhile is left alone. Without one, the window still names the button, though the keyboard has left it.
                if (FocusManager.GetFocusedElement(this) is { } place && place != this && place != waiting) waiting = null;
                else if (!IsActive) lost = true;
                else FindPlace();
            });
        };
        // Later, because Windows is still handing over the keyboard here, or a click gives it a place of its own.
        Activated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!lost || !IsActive) return;
            lost = false;
            if (FocusManager.GetFocusedElement(this) is not { } held || held == this || held == waiting || Holder(held) is not { IsVisible: true }) FindPlace();
            waiting = null;
        });
        // Windows tells a screen reader only when asked to.
        model.PropertyChanged += (_, e) =>
        {
            var text = e.PropertyName switch
            {
                nameof(TokensModel.Problem) when model.Problem.Length > 0 => ProblemText,
                nameof(TokensModel.BudgetAnswer) when model.BudgetAnswer.Length > 0 => BudgetAnswer,
                nameof(TokensModel.OnAnswer) when model.OnAnswer.Length > 0 => OnAnswer,
                nameof(TokensModel.DateProblem) when model.DateProblem.Length > 0 => DateText,
                _ => null,
            };
            if (text is not null) Tell(text);
            // It can take a line of its own, below what is on screen.
            if (text == BudgetAnswer) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => BudgetAnswer.BringIntoView());
        };
        Calendar.Moved += () =>
        {
            // With large text the two can be far apart. The square matters most, so it comes last.
            DayText.BringIntoView();
            Scroller.UpdateLayout();
            Calendar.ShowChosen();
            Tell(DayText);
        };
        Closed += (_, _) => { minute.Stop(); model.Close(); };
    }

    /// The figures of a line go under its name when there isn't room beside it.
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    private static void Tell(UIElement text) =>
        (UIElementAutomationPeer.FromElement(text) ?? UIElementAutomationPeer.CreatePeerForElement(text)).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    private static UIElement? Holder(IInputElement held) => held as UIElement ?? (held as Hyperlink)?.Parent as UIElement;

    internal void FindPlace()
    {
        var button = waiting;
        waiting = null;
        if (button?.Focus() == true) return;
        // A new line has no link until it is laid out.
        List.UpdateLayout();
        if (BackButton.Focus()) return;
        var line = List.Items.Cast<TokenLine>().FirstOrDefault(l => l.Opens && l.Chat == chat);
        var link = line is not null && List.ItemContainerGenerator.ContainerFromItem(line) is ContentPresenter row ? List.ItemTemplate.FindName("OpenLink", row) as Hyperlink : null;
        if (link?.Focus() != true) SplitChoice.Focus();
    }

    private void Remember(object sender, RoutedEventArgs e) => chat = (((Hyperlink)sender).DataContext as TokenLine)?.Chat ?? chat;

    private async void OpenChat(object sender, RoutedEventArgs e)
    {
        // A screen reader can press it without going there first.
        ((Hyperlink)sender).Focus();
        await model.OpenChatAsync(((TokenLine)((Hyperlink)sender).DataContext).Chat);
    }

    private async void CloseChat(object sender, RoutedEventArgs e)
    {
        BackButton.Focus();
        await model.CloseChatAsync();
    }

    private void ShowEverything(object sender, RoutedEventArgs e)
    {
        // The button is of no use now, and would take the keyboard's place with it.
        FilterButton.Focus();
        model.ShowEverything();
    }

    /// A list keeps the wheel even at its end, and the window would seem stuck.
    private void PassWheelOn(object sender, MouseWheelEventArgs e)
    {
        var list = (ScrollViewer)sender;
        if (e.Delta > 0 ? list.VerticalOffset > 0 : list.VerticalOffset < list.ScrollableHeight) return;
        e.Handled = true;
        Scroller.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private async void Count(object sender, RoutedEventArgs e) => await model.CountAsync();
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private void ShowMore(object sender, RoutedEventArgs e)
    {
        var menu = MoreButton.ContextMenu;
        (menu.PlacementTarget, menu.Placement, menu.IsOpen) = (MoreButton, PlacementMode.Top, true);
    }

    // Popups don't inherit the scale of the window they belong to.
    private void ScaleMenu(object sender, RoutedEventArgs e) => ((ContextMenu)sender).LayoutTransform = Root.LayoutTransform;

    private void MakePicture(object sender, RoutedEventArgs e) => new SharePictureDialog(model) { Owner = this }.ShowDialog();
    private void SaveBudget(object sender, RoutedEventArgs e) => model.SaveBudget();
    private void BudgetKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        model.SaveBudget();
    }
    private void ShowSubscriptions(object sender, RoutedEventArgs e) => OpenSubscriptions();
    private void ShowPrices(object sender, RoutedEventArgs e) => new PricesDialog(model) { Owner = this }.ShowDialog();

    private void ShowPlaces(object sender, RoutedEventArgs e) => new PlacesDialog(model) { Owner = this }.ShowDialog();

    private async void CountAgain(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Forget the counts and make them again from the chats still on this PC?\n\n"
            + "Claude Code deletes old chats after a while. Chats that are gone can’t be counted again, so older totals may drop.",
            "Start over", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK) await model.CountAsync(again: true);
    }

    private async void Erase(object sender, RoutedEventArgs e)
    {
        if (!Confirm(model.EraseQuestion)) return;
        await model.EraseAsync();
        // What had the keyboard may be gone.
        if (model.IsOff && IsActive && FocusManager.GetFocusedElement(this) != MoreButton) OnButton.Focus();
        Tell(StateText);
    }

    private async void TurnOn(object sender, RoutedEventArgs e)
    {
        // The button goes away, and would take the keyboard's place with it.
        MoreButton.Focus();
        await model.TurnOnAsync();
        if (model.IsOff) OnButton.Focus();
        else Tell(StateText);
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"omnigraft-tokens-{DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}.csv", Filter = "Spreadsheet file (*.csv)|*.csv", DefaultExt = ".csv" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var text = await model.ExportAsync();
            // Excel reads letters outside English only with the mark at the start.
            await System.IO.File.WriteAllTextAsync(dialog.FileName, text, new UTF8Encoding(true));
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Problem.Describe(problem, "The file couldn’t be saved."), "OmniGraft", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
