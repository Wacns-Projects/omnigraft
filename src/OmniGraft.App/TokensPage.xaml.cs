using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Tokens and their estimated price, from the records on this PC.</summary>
internal partial class TokensPage : AppPage
{
    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(TokensPage));
    public static readonly DependencyProperty FigureColumnsProperty =
        DependencyProperty.Register(nameof(FigureColumns), typeof(int), typeof(TokensPage), new(4));
    public static readonly DependencyProperty YearColumnsProperty =
        DependencyProperty.Register(nameof(YearColumns), typeof(int), typeof(TokensPage), new(3));

    /// In high contrast all apps have the same colour, so the chart isn't split by app. The text of a column still is.
    public static readonly DependencyProperty IsPlainProperty =
        DependencyProperty.Register(nameof(IsPlain), typeof(bool), typeof(TokensPage));

    private readonly TokensModel model;
    /// The chat that was opened, or whose link has the keyboard.
    private string chat = "";
    /// The keyboard's place went while another window was in use.
    private bool lost;
    /// The button that had the keyboard when a count turned it off.
    private Button? waiting;

    /// The main window has the list, and opens it only once.
    public Action OpenSubscriptions { get; init; } = () => { };

    /// When limits reset and plans renew. It stands in the tab Limits, and on the page itself while nothing is counted, as there are no tabs then.
    public ResetsBox? Resets
    {
        get;
        init
        {
            field = value;
            PlaceResets();
            model.PropertyChanged += (_, _) => PlaceResets();
        }
    }

    private void PlaceResets()
    {
        var place = model.IsOff ? ResetsWhenOff : ResetsPlace;
        if (Resets is null || Resets.Parent == place) return;
        if (Resets.Parent is Decorator before) before.Child = null;
        place.Child = Resets;
    }

    internal void ShowResets()
    {
        Tabs.SelectedItem = LimitsTab;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Resets?.TakeKeyboard());
    }

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }

    public TokensPage(TokensModel model)
    {
        Confirm = text => QuestionBox.Asks(Host, text, Phrase.Of("Erase counts"));
        DataContext = this.model = model;
        asOpened = model.Noted();
        (Title, Wanted, Least) = (Phrase.Of("Usage and cost"), new(720, 760), new(460, 360));
        InitializeComponent();
        Languages.Dress(this);
        // The model says when it isn't saved.
        TypedText.Keep(BudgetBox);
        TypedText.Keep(DayHoursBox);
        TypedText.Keep(WeekHoursBox);
        // It stays the same while they move from tab to tab, or the boxes would lose their choice on the way.
        Filters.DataContext = model;
        SetBinding(IsPlainProperty, new Binding { Path = new("(0)", typeof(SystemParameters).GetProperty(nameof(SystemParameters.HighContrast))), Mode = BindingMode.OneWay });
        // These have no word on them that could show the key, or not always.
        foreach (var (key, part) in new (string, UIElement)[] { ("R", RefreshButton), ("E", ExportButton), ("M", MoreButton), ("S", SplitChoice) }) AccessKeyManager.Register(key, part);
        ShowFilters();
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
        OnceLoaded(() => model.CountAsync());
        // The page stays as long as the app, so it reads everything only once by itself.
        IsVisibleChanged += async (_, _) => { if (IsLoaded && IsVisible) await model.ComeBackAsync(); };
        Activated += async (_, _) => await model.LookAgainAsync();
        // A limit can be read or reset while the window stays in front.
        var minute = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        // Coming back to the page looks again too.
        minute.Tick += async (_, _) => { if (IsVisible) await model.LookAgainAsync(); };
        minute.Start();
        SizeChanged += (_, _) => Fit();
        BudgetFigure.IsVisibleChanged += (_, _) => Fit();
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
            if (e.PropertyName is not "" || Held is not { } held) return;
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
            if (!model.CanCount) { if (Held == RefreshButton) waiting = RefreshButton; }
            else if (waiting is not null) Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (waiting is null || !model.CanCount) return;
                // A place chosen meanwhile is left alone. Without one, the window still names the button, though the keyboard has left it.
                if (Held is { } place && place != Host && place != waiting) waiting = null;
                else if (!IsActive) lost = true;
                else FindPlace();
            });
        };
        // Later, because Windows is still handing over the keyboard here, or a click gives it a place of its own.
        Activated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!lost || !IsActive) return;
            lost = false;
            if (Held is not { } held || held == Host || held == waiting || Holder(held) is not { IsVisible: true }) FindPlace();
            waiting = null;
        });
        // Windows tells a screen reader only when asked to.
        model.PropertyChanged += (_, e) =>
        {
            var text = e.PropertyName switch
            {
                nameof(TokensModel.Problem) when model.Problem.Length > 0 => ProblemText,
                nameof(TokensModel.OnAnswer) when model.OnAnswer.Length > 0 => OnAnswer,
                nameof(TokensModel.DateProblem) when model.DateProblem.Length > 0 => DateText,
                _ => null,
            };
            if (text is not null) MainWindow.Announce(text);
        };
        model.MonthBudget.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(TokenBudget.Answer) || model.MonthBudget.Answer.Length == 0) return;
            MainWindow.Announce(BudgetAnswer);
            // It can take a line of its own, below what is on screen.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => BudgetAnswer.BringIntoView());
        };
        model.Hours.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(TokenHours.Answer) || model.Hours.Answer.Length == 0) return;
            MainWindow.Announce(HoursAnswer);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => HoursAnswer.BringIntoView());
        };
        Calendar.Moved += () =>
        {
            // With large text the two can be far apart. The square matters most, so it comes last.
            DayText.BringIntoView();
            Scroller.UpdateLayout();
            Calendar.ShowChosen();
            MainWindow.Announce(DayText);
        };
        Closed += (_, _) => { minute.Stop(); model.Close(); };
    }

    /// The figures of a line go under its name when there isn't room beside it.
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }
    public bool IsPlain { get => (bool)GetValue(IsPlainProperty); set => SetValue(IsPlainProperty, value); }
    /// How many figures stand beside each other.
    public int FigureColumns { get => (int)GetValue(FigureColumnsProperty); set => SetValue(FigureColumnsProperty, value); }
    public int YearColumns { get => (int)GetValue(YearColumnsProperty); set => SetValue(YearColumnsProperty, value); }

    private void Fit()
    {
        IsNarrow = ActualWidth < 520;
        // In a low window, such as with large text, the title and its buttons scroll away with the rest, or little room would be left.
        if (ActualHeight < 400 != (Header.Parent == Inside))
        {
            var held = Header.IsKeyboardFocusWithin ? Keyboard.FocusedElement : null;
            if (Header.Parent == Root) { Root.Children.Remove(Header); Inside.Children.Insert(0, Header); }
            else { Inside.Children.Remove(Header); Root.Children.Insert(0, Header); }
            held?.Focus();
        }
        // Without a budget there are three.
        FigureColumns = ActualWidth < 330 ? 1 : BudgetFigure.Visibility != Visibility.Visible ? IsNarrow ? 2 : 3 : ActualWidth < 740 ? 2 : 4;
        YearColumns = ActualWidth < 330 ? 1 : IsNarrow ? 2 : 3;
    }

    public override async void TimesChanged()
    {
        Resets?.Show();
        try { await model.TimesChanged(); }
        catch (Exception e) when (e is OperationCanceledException) { }
    }

    /// The old lines stay out of sight until the others are there. The page itself stays, and the keyboard with it.
    public override async void NamesChanged()
    {
        Opacity = 0;
        Resets?.Show();
        try
        {
            Task shown = model.NamesChanged();
            while (!shown.IsCompleted) { await shown; shown = model.Showing.IsCompleted ? model.Looking : model.Showing; }
        }
        catch (Exception e) when (e is OperationCanceledException) { }
        finally { Opacity = 1; }
    }

    /// Before anybody chose anything.
    private readonly LeftUsage? asOpened;
    internal override LeftPage? Noted()
    {
        var resets = Resets?.Noted();
        if (model.Noted() is not { } usage || Resets is not null && resets is null) return null;
        return new()
        {
            Part = Tabs.SelectedIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), Account = model.Account ?? "", ShowsFilters = model.IsFilterOpen, Scrolled = Scroller.VerticalOffset, Usage = usage, Resets = resets,
        };
    }

    protected override async Task PutBackAsync(LeftPage left)
    {
        if (Tabs.SelectedIndex == 0 && int.TryParse(left.Part, out var tab) && tab >= 0 && tab < Tabs.Items.Count) Tabs.SelectedIndex = tab;
        if (left.Resets is not null) Resets?.PutBack(left.Resets);
        // Before everything is counted, a filter or a chat could seem to be gone.
        await FirstRead;
        await model.PutBackAsync(left, asOpened);
        await ScrollBackAsync(() => Scroller, left.Scrolled);
    }

    /// Work begins at the tabs, or at the one button there is while counting is off.
    public override void TakeKeyboard()
    {
        if ((model.IsOff ? OnButton : (UIElement)Tabs.SelectedItem).Focus()) return;
        base.TakeKeyboard();
    }

    /// For the pictures: one of the tabs instead of the first.
    internal static MainWindow At(string view, MainWindow window)
    {
        var page = (TokensPage)window.Page;
        page.Tabs.SelectedItem = view switch { "tokens-plans" => page.PlansTab, "tokens-limits" or "tokens-resets" or "tokens-look" or "tokens-look-chats" or "tokens-look-none" or "tokens-look-change" or "tokens-look-early" => page.LimitsTab, "tokens-activity" => page.ActivityTab, _ => page.OverviewTab };
        // One limit with a past to look at, one of which not everything can be said, and one that buys less than before.
        (Core.Provider App, string Label)? limit = view switch { "tokens-look" or "tokens-look-chats" or "tokens-look-early" => (Core.Provider.ChatGpt, "weekly"), "tokens-look-none" => (Core.Provider.Claude, "5-hour"), "tokens-look-change" => (Core.Provider.ChatGpt, "5-hour"), _ => null };
        if (view == "tokens-look-chats") page.model.LookByChat = true;
        if (limit is { } its) page.model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TokensModel.LookChoices)) page.model.LookAt = page.model.LookKeyOf(its.App, its.Label);
            // The list above it can be longer than the picture.
            if (e.PropertyName == nameof(TokensModel.Look)) page.Dispatcher.BeginInvoke(() => page.LookBox.BringIntoView(new(0, 0, 1, 5000)), System.Windows.Threading.DispatcherPriority.Background);
        };
        if (view == "tokens-resets") page.Resets!.As(isList: true, period: 2);
        return window;
    }

    private void TabChosen(object sender, SelectionChangedEventArgs e)
    {
        // The boxes inside tell of their choices the same way.
        if (e.Source != Tabs) return;
        ShowFilters();
        // The budget may have come or gone on another tab, which its figure doesn't tell.
        if (IsLoaded) Fit();
        Scroller.ScrollToTop();
    }

    /// The choices go to the tab on screen, and those that change nothing there go away.
    private void ShowFilters()
    {
        // Also called while the page is being made.
        if (Filters is null || ActivityFilters is null) return;
        var tab = Tabs.SelectedItem;
        var place = tab == PlansTab ? PlansFilters : tab == LimitsTab ? LimitsFilters : tab == ActivityTab ? ActivityFilters : OverviewFilters;
        if (Filters.Parent != place)
        {
            ((Decorator)Filters.Parent).Child = null;
            place.Child = Filters;
        }
        static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        PeriodChoice.Visibility = OwnPart.Visibility = If(place == OverviewFilters);
        MeasureChoice.Visibility = If(place == OverviewFilters || place == ActivityFilters);
        FilterButton.Visibility = FilterPart.Visibility = If(place != PlansFilters);
    }

    /// The keyboard belongs on one of its parts, where the arrow keys choose.
    private void GoToSplit(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus == SplitChoice) (SplitChoice.ItemContainerGenerator.ContainerFromItem(SplitChoice.SelectedItem) as UIElement)?.Focus();
    }

    /// A click with Ctrl takes the choice away, but the list is still split that way.
    private void SplitChosen(object sender, SelectionChangedEventArgs e)
    {
        if (SplitChoice.SelectedItem is null) SplitChoice.SelectedItem = SplitChoice.Items.Cast<ListBoxItem>().First(i => Equals(i.Tag, model.Split));
    }

    private void ShowMany(object sender, RoutedEventArgs e) => model.ShowMany();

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

    private void ShowMore(object sender, RoutedEventArgs e)
    {
        var menu = MoreButton.ContextMenu;
        (menu.PlacementTarget, menu.Placement, menu.IsOpen) = (MoreButton, PlacementMode.Bottom, true);
    }

    private void MakePicture(object sender, RoutedEventArgs e) => new SharePictureDialog(model) { Owner = Host }.ShowDialog();
    private void SaveBudget(object sender, RoutedEventArgs e) => model.MonthBudget.Save();
    private void BudgetKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        model.MonthBudget.Save();
    }
    private void SaveHours(object sender, RoutedEventArgs e) => model.Hours.Save();
    private void HoursKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        model.Hours.Save();
    }
    private void ShowSubscriptions(object sender, RoutedEventArgs e) => OpenSubscriptions();
    private void ShowPrices(object sender, RoutedEventArgs e) => new PricesDialog(model) { Owner = Host }.ShowDialog();

    /// Opened by the window, which has all accounts.
    public Action OpenComputers { get; init; } = () => { };
    public Action OpenPhone { get; init; } = () => { };
    public Action OpenMetrics { get; init; } = () => { };
    public Action<Window, Account> OpenCodeSettings { get; init; } = (_, _) => { };
    // Names of helpers, branches and pull requests are real ones.
    private void ShowSavings(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) new SavingsDialog(Host, model, OpenCodeSettings).ShowDialog(); }
    private void ShowMetrics(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) OpenMetrics(); }
    private void ShowComputers(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) OpenComputers(); }
    private void ShowPhone(object sender, RoutedEventArgs e) => OpenPhone();

    private void ShowPlaces(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) new PlacesDialog(model) { Owner = Host }.ShowDialog(); }

    private async void CountAgain(object sender, RoutedEventArgs e)
    {
        if (QuestionBox.Asks(Host, Phrase.Of("Forget the counts and make them again from the chats still on this PC?") + "\n\n"
            + Phrase.Of("Claude Code deletes old chats after a while. Chats that are gone can’t be counted again, so older totals may drop."),
            Phrase.Of("Start over"))) await model.CountAsync(again: true);
    }

    private async void Erase(object sender, RoutedEventArgs e)
    {
        if (!Confirm(model.EraseQuestion)) return;
        await model.EraseAsync();
        // What had the keyboard may be gone.
        if (model.IsOff && IsActive && Held != MoreButton) OnButton.Focus();
        MainWindow.Announce(StateText);
    }

    private async void TurnOn(object sender, RoutedEventArgs e)
    {
        // The button goes away, and would take the keyboard's place with it.
        MoreButton.Focus();
        await model.TurnOnAsync();
        if (model.IsOff) OnButton.Focus();
        else MainWindow.Announce(StateText);
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"omnigraft-tokens-{DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}.csv", Filter = Phrase.Of("Spreadsheet file (*.csv)") + "|*.csv", DefaultExt = ".csv" };
        if (dialog.ShowDialog(Host) != true) return;
        try
        {
            var text = await model.ExportAsync();
            // Excel reads letters outside English only with the mark at the start.
            await System.IO.File.WriteAllTextAsync(dialog.FileName, text, new UTF8Encoding(true));
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException)
        {
            QuestionBox.Tell(Host, Problem.Describe(problem, Phrase.Of("The file couldn’t be saved.")));
        }
    }
}
