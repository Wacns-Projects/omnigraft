using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>The notifications of the last weeks, also those that were held back. While it is open, names can be hidden or shown: it stays where it is and writes them anew.</summary>
internal partial class PastNoticesDialog : Window, IWritesNames
{
    private readonly MainModel model;
    private readonly PastNoticesModel past;
    private readonly TaskCompletionSource ready = new();
    private bool leading;
    /// The last time the list was read.
    private Task loading = Task.CompletedTask;
    internal Task Ready => ready.Task;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }
    /// Where the chosen one leads, for the window that opened this one.
    internal Action<MainWindow>? Chosen { get; private set; }

    public PastNoticesDialog(MainModel model)
    {
        (this.model, past) = (model, new(model));
        InitializeComponent();
        DataContext = past;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(640 * TextSize.Scale, SystemParameters.WorkArea.Height);
        (MinWidth, MinHeight) = (Math.Min(340 * TextSize.Scale, Width), Math.Min(300 * TextSize.Scale, Height));
        Confirm = text => QuestionBox.Asks(this, text, Title);
        model.NoticesChanged += LoadAgain;
        model.NamesChanged += NamesChanged;
        Closed += (_, _) => { model.NoticesChanged -= LoadAgain; model.NamesChanged -= NamesChanged; };
        Loaded += async (_, _) =>
        {
            var reading = past.ReadAsync();
            if (await Task.WhenAny(reading, Task.Delay(400)) != reading) past.SayReading();
            past.Show(await reading);
            TakeKeyboard();
            ready.TrySetResult();
        };
    }

    private void LoadAgain() => loading = LoadAgainAsync();

    /// One can come while the list is open. The chosen one stays chosen, and what is being read stays where it is.
    private async Task LoadAgainAsync()
    {
        var read = await past.ReadAsync();
        Write(() => past.Show(read));
    }

    private void NamesChanged()
    {
        Trouble.Text = HiddenNames.Said(Trouble.Text, NotCleared);
        Write(past.NamesChanged);
    }
    private const string NotCleared = "The list couldn’t be cleared.";

    private void Write(Action rows)
    {
        var said = past.Rows.Where(r => r.Answer.Length > 0).Select(r => (r.Notice.Id, At: AnswerOf(r) is { } text ? Messages.NewsAt(text) : 0)).ToList();
        var (chosen, hadKeyboard, place) = ((List.SelectedItem as PastNoticeRow)?.Notice.Id, List.IsKeyboardFocusWithin, TopRow());
        rows();
        List.SelectedItem = past.Rows.FirstOrDefault(r => r.Notice.Id == chosen);
        // This brings the chosen one into sight, which the person may have scrolled away from.
        if (hadKeyboard) TakeKeyboard();
        ScrollBack(place);
        foreach (var (id, at) in said) if (past.Rows.FirstOrDefault(r => r.Notice.Id == id) is { } row && AnswerOf(row) is { } text) Messages.GiveAge(text, at);
    }

    /// Null while the row is out of sight.
    private TextBlock? AnswerOf(PastNoticeRow row) => List.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem item ? TextIn(item, "Answer") : null;
    private static TextBlock? TextIn(DependencyObject part, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(part); i++)
            if (VisualTreeHelper.GetChild(part, i) is var child && ((child is TextBlock its && its.Name == name ? its : null) ?? TextIn(child, name)) is { } found) return found;
        return null;
    }

    private ScrollViewer? Scroller => Under(List);
    private static ScrollViewer? Under(DependencyObject part)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(part); i++)
            if (VisualTreeHelper.GetChild(part, i) is var child && (child as ScrollViewer ?? Under(child)) is { } found) return found;
        return null;
    }

    private double? TopOf(object row) => List.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem { IsVisible: true } item ? item.TranslatePoint(new(), List).Y : null;

    /// The first row in sight and where it stands. Null at the very top, where a new one may push the others down.
    private (Guid Id, double Top)? TopRow()
    {
        if (Scroller is not { VerticalOffset: > 0.5 }) return null;
        foreach (var row in past.Rows)
            if (TopOf(row) is { } top && top + ((ListBoxItem)List.ItemContainerGenerator.ContainerFromItem(row)).ActualHeight > 0) return (row.Notice.Id, top);
        return null;
    }

    private void ScrollBack((Guid Id, double Top)? place)
    {
        List.UpdateLayout();
        if (Scroller is not { } scroller) return;
        if (place is not var (id, was)) { scroller.ScrollToTop(); return; }
        if (past.Rows.FirstOrDefault(r => r.Notice.Id == id) is not { } row) return;
        List.ScrollIntoView(row);
        // Heights of rows that were never in sight are only guessed, so the first step can miss a little.
        for (var i = 0; i < 3; i++)
        {
            List.UpdateLayout();
            if (TopOf(row) is not { } top || Math.Abs(top - was) < 1) return;
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + top - was);
        }
        List.UpdateLayout();
    }

    private void TakeKeyboard()
    {
        if (!past.HasRows) { CloseButton.Focus(); return; }
        if (List.SelectedIndex < 0) List.SelectedIndex = 0;
        // Without its rows, the list would scroll a moment later, over what comes after this.
        List.UpdateLayout();
        List.ScrollIntoView(List.SelectedItem);
        List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromItem(List.SelectedItem) is ListBoxItem item) item.Focus(); else List.Focus();
    }

    private async void RowClicked(object sender, MouseButtonEventArgs e) => await LeadAsync((PastNoticeRow)((ListBoxItem)sender).DataContext);

    private async void ListKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space) || List.SelectedItem is not PastNoticeRow row) return;
        e.Handled = true;
        if (!e.IsRepeat) await LeadAsync(row);
    }

    internal async Task LeadAsync(PastNoticeRow row)
    {
        // Finding a window takes a moment.
        if (leading) return;
        leading = true;
        try
        {
            foreach (var other in past.Rows) other.Answer = "";
            var (go, answer) = await past.LeadAsync(row.Notice);
            if (!IsVisible) return;
            if (go is not null) { Chosen = go; Close(); return; }
            // The list can have been read again meanwhile.
            row = past.Rows.FirstOrDefault(r => r.Notice.Id == row.Notice.Id) ?? row;
            row.Answer = answer;
            // It makes the row higher, which can be the last one in sight.
            List.UpdateLayout();
            List.ScrollIntoView(row);
            // Now, so that one that comes at this moment finds the list where it will be.
            List.UpdateLayout();
            MainWindow.Tell(List, answer);
            if (AnswerOf(row) is { } text) Messages.Told(text);
        }
        finally { leading = false; }
    }

    private async void Clear(object sender, RoutedEventArgs e)
    {
        // Others can come while the question is open, and nobody was asked about those.
        var asked = past.Rows.Select(r => r.Notice.Id).Concat(past.LeftOut).ToHashSet();
        if (!Confirm($"{past.ClearQuestion}\n\nThis can’t be undone. Notifications that are still held back come all the same.")) return;
        Trouble.Text = "";
        try { await model.RemoveNoticesAsync(asked); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Trouble.Text = Problem.Describe(ex, NotCleared);
            MainWindow.Announce(Trouble);
            return;
        }
        await loading;
        if (!IsVisible) return;
        // The button is off now, unless others came.
        TakeKeyboard();
        MainWindow.Tell(CloseButton, past.HasRows ? $"Deleted. {(past.Rows.Count == 1 ? "1 notification has" : $"{past.Rows.Count} notifications have")} come since." : "The list is empty.");
    }
}
