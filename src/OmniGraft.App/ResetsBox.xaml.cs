using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>When limits reset and plans renew, as a time line or as a list, and as a file for a calendar.</summary>
internal partial class ResetsBox : UserControl
{
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(ResetsBox));
    public static readonly DependencyProperty NameWidthProperty = DependencyProperty.Register(nameof(NameWidth), typeof(GridLength), typeof(ResetsBox), new(new GridLength(WideName)));
    public static readonly DependencyProperty SpanProperty = DependencyProperty.Register(nameof(Span), typeof(ResetSpan), typeof(ResetsBox));
    private const double WideName = 300;
    private readonly MainModel model;
    private readonly ObservableCollection<ResetRow> lines = [];
    private bool isFilling;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string?> ChooseFile { get; set; }

    public ResetsBox(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Lines.ItemsSource = lines;
        ChooseFile = () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "omnigraft-resets.ics", Filter = Phrase.Of("Calendar file (*.ics)") + "|*.ics", DefaultExt = ".ics" };
            return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
        };
        foreach (var (name, _) in ResetCalendar.Periods) PeriodChoice.Items.Add(new ListBoxItem { Content = name });
        (isFilling, PeriodChoice.SelectedIndex, FormChoice.SelectedIndex, isFilling) = (true, UsualPeriod, UsualForm, false);
        SizeChanged += (_, _) => { IsNarrow = ActualWidth < 620; NameWidth = new(IsNarrow ? 0 : WideName); };
        // Every minute too, as time goes on.
        Loaded += (_, _) => { model.UsageShown -= ShowIfSeen; model.UsageShown += ShowIfSeen; Show(); };
        Unloaded += (_, _) => model.UsageShown -= ShowIfSeen;
        IsVisibleChanged += (_, _) => ShowIfSeen();
        Show();
    }

    /// The name of an account stands above its line when there isn't room beside it.
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }
    public GridLength NameWidth { get => (GridLength)GetValue(NameWidthProperty); set => SetValue(NameWidthProperty, value); }

    public ResetSpan? Span { get => (ResetSpan?)GetValue(SpanProperty); set => SetValue(SpanProperty, value); }

    private void ShowIfSeen() { if (IsVisible) Show(); }

    private void Choose(object sender, SelectionChangedEventArgs e)
    {
        // A click with Ctrl takes the choice away.
        if (((ListBox)sender).SelectedIndex < 0) { ((ListBox)sender).SelectedItem = e.RemovedItems[0]; return; }
        if (!isFilling) Show();
    }

    /// Again when names are hidden or another clock is chosen, too. Lines that say the same stay as they are, or the page would move and a screen reader lose its place every minute.
    public void Show()
    {
        var (now, days) = (model.Now, ResetCalendar.Periods[PeriodChoice.SelectedIndex].Days);
        var rows = ResetCalendar.In(model.ResetRows(), now, days);
        var (all, shown) = (rows.SelectMany(r => r.All).ToList(), rows.SelectMany(r => r.Marks).ToList());
        static Visibility If(bool isThere) => isThere ? Visibility.Visible : Visibility.Collapsed;
        (Nothing.Visibility, Something.Visibility) = (If(rows.Count == 0), If(rows.Count > 0));
        var isList = FormChoice.SelectedIndex == 1;
        (TimeLine.Visibility, DayList.Visibility) = (If(!isList), If(isList));

        Put(KeyList, ResetCalendar.Key(shown), (a, b) => a == b);
        Span = new(now, now.AddDays(days));
        Fill(rows);
        Put(DayItems, ResetCalendar.Days(rows, now), (a, b) => a.LooksLike(b));
        NoDays.Visibility = If(shown.Count == 0);

        var later = all.Where(m => !shown.Contains(m)).OrderBy(m => m.Moment).ToList();
        LaterText.Text = later.Count == 0 ? "" : Phrase.Count(later.Count, $"1 more date after this time, the next on {Wording.Day(later[0].Day, model.Today, Wording.Dates)}.", $"{Numbers.Count(later.Count):count} more dates after this time, the next on {Wording.Day(later[0].Day, model.Today, Wording.Dates)}.");
        LaterText.Visibility = If(later.Count > 0);
        ShortText.Visibility = If(all.Any(m => m.What.Kind == Core.ResetKind.Short));
        var without = model.WithoutReset();
        Put(UnknownList, without, (a, b) => a == b);
        Unknown.Visibility = If(without.Count > 0);
        PlansProblem.Text = model.Subscriptions.Problem.Length > 0 ? Phrase.Of("Renewals are missing here.") + " " + model.Subscriptions.Problem : "";
        PlansProblem.Visibility = If(PlansProblem.Text.Length > 0);
    }

    private static void Put<T>(ItemsControl list, IReadOnlyList<T> items, Func<T, T, bool> isSame)
    {
        if (list.ItemsSource is IReadOnlyList<T> old && old.Count == items.Count && old.Zip(items).All(i => isSame(i.First, i.Second))) return;
        list.ItemsSource = items;
    }

    /// The account that is chosen stays so, and the keyboard with it. Only lines that say something else are changed, and the one with the keyboard is never made again,
    /// as the page would scroll to it.
    private void Fill(IReadOnlyList<ResetRow> rows)
    {
        var chosen = (Lines.SelectedItem as ResetRow)?.Key;
        var held = Lines.IsKeyboardFocusWithin ? ((Keyboard.FocusedElement as FrameworkElement)?.DataContext as ResetRow)?.Key : null;
        var (place, isGone) = (lines.ToList().FindIndex(r => r.Key == held), held is not null && rows.All(r => r.Key != held));
        foreach (var old in lines.Where(l => rows.All(r => r.Key != l.Key)).ToList()) lines.Remove(old);
        for (var i = 0; i < rows.Count; i++)
        {
            // Those before the one with the keyboard go away and come back after it.
            if (rows[i].Key == held) while (lines[i].Key != held) lines.RemoveAt(i);
            if (i < lines.Count && lines[i].Key == rows[i].Key) { if (!lines[i].LooksLike(rows[i])) lines[i] = rows[i]; continue; }
            if (lines.FirstOrDefault(l => l.Key == rows[i].Key) is { } later) lines.Remove(later);
            lines.Insert(i, rows[i]);
        }
        if ((Lines.SelectedItem as ResetRow)?.Key != chosen) Lines.SelectedItem = lines.FirstOrDefault(r => r.Key == chosen);
        if (!isGone || lines.Count == 0) return;
        Lines.UpdateLayout();
        (Lines.ItemContainerGenerator.ContainerFromIndex(Math.Clamp(place, 0, lines.Count - 1)) as UIElement)?.Focus();
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (ChooseFile() is not { } file) return;
        SaveButton.IsEnabled = false;
        SaveAnswer.Text = await model.SaveCalendarAsync(file);
        SaveButton.IsEnabled = true;
        SaveButton.Focus();
        MainWindow.Announce(SaveAnswer);
    }

    /// For the pictures.
    internal ResetsBox As(bool isList, int period = 1) { (FormChoice.SelectedIndex, PeriodChoice.SelectedIndex) = (isList ? 1 : 0, period); return this; }
    /// For a second way here.
    internal void TakeKeyboard()
    {
        BringIntoView();
        if (PeriodChoice.IsVisible) (PeriodChoice.ItemContainerGenerator.ContainerFromIndex(PeriodChoice.SelectedIndex) as UIElement)?.Focus();
    }
}
