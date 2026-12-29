using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What was dictated before, to copy it again or delete it. It closes when names are hidden, as nobody knows which names were spoken.</summary>
internal partial class DictationsDialog : Window
{
    private readonly Dictation dictation;
    private readonly DictationsModel past;
    private Task loading = Task.CompletedTask;
    private readonly TaskCompletionSource ready = new();
    internal Task Ready => ready.Task;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }

    public static void Open(Window owner, Dictation dictation) { if (HiddenNames.MayShowReal(owner)) new DictationsDialog(dictation) { Owner = owner }.ShowDialog(); }

    public DictationsDialog(Dictation dictation)
    {
        (this.dictation, past) = (dictation, new(dictation));
        InitializeComponent();
        Languages.Dress(this);
        DataContext = past;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 600, 640, leastWidth: 340, leastHeight: 300);
        Confirm = text => QuestionBox.Asks(this, text, Title);
        dictation.PastChanged += LoadAgain;
        dictation.PropertyChanged += CloseWhenHidden;
        Closed += (_, _) => { dictation.PastChanged -= LoadAgain; dictation.PropertyChanged -= CloseWhenHidden; };
        Loaded += async (_, _) =>
        {
            await (loading = past.LoadAsync());
            TakeKeyboard(0);
            ready.TrySetResult();
        };
    }

    /// Names can be hidden from elsewhere meanwhile, such as by a key.
    private void CloseWhenHidden(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (dictation.HidesWords) Close(); }

    private void LoadAgain() => loading = LoadAgainAsync();

    /// One can come while the list is open, and the keyboard would leave the list with its old rows.
    private async Task LoadAgainAsync()
    {
        var hadKeyboard = List.IsKeyboardFocusWithin;
        await past.LoadAsync();
        if (hadKeyboard) TakeKeyboard(0);
    }

    /// The chosen row, or the one at this place.
    private void TakeKeyboard(int place)
    {
        if (!past.HasRows) { CloseButton.Focus(); return; }
        past.Chosen ??= past.Rows[Math.Clamp(place, 0, past.Rows.Count - 1)];
        List.UpdateLayout();
        List.ScrollIntoView(past.Chosen);
        List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromItem(past.Chosen) is ListBoxItem item) item.Focus(); else List.Focus();
    }

    private void ListKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Delete)) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        if (e.Key == Key.Enter) CopyChosen(sender, e); else DeleteChosen(sender, e);
    }

    private void RowClicked(object sender, MouseButtonEventArgs e) { if ((e.OriginalSource as FrameworkElement)?.DataContext is DictationRow) CopyChosen(sender, e); }

    private void CopyChosen(object sender, RoutedEventArgs e)
    {
        if (past.Chosen is { } row) Say(dictation.CopyPast(row.Its));
    }

    private async void DeleteChosen(object sender, RoutedEventArgs e)
    {
        if (past.Chosen is { } row) await DeleteAsync(new HashSet<Guid> { row.Its.Id }, Phrase.Of("Delete this dictation from the list?"));
    }

    private async void DeleteAll(object sender, RoutedEventArgs e) =>
        // Others can come while the question is open, and nobody was asked about those.
        await DeleteAsync(past.Rows.Select(r => r.Its.Id).ToHashSet(), past.HasRows ? Phrase.Count(past.Rows.Count, $"Delete the dictation from this list?", $"Delete all {Numbers.Count(past.Rows.Count):count} dictations from this list?") : Phrase.Of("Delete the list? It is damaged and can’t be read."));

    private async Task DeleteAsync(HashSet<Guid> asked, string question)
    {
        var place = Math.Max(0, List.SelectedIndex);
        if (!Confirm($"{question}\n\n{Phrase.Of("This can’t be undone.")}")) return;
        past.Answer = "";
        try { await dictation.RemovePastAsync(asked); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Say(Problem.Describe(ex, Phrase.Of("Nothing could be deleted.")));
            return;
        }
        await loading;
        if (!IsVisible) return;
        TakeKeyboard(place);
        Say(Phrase.Of("Deleted."));
    }

    private void Say(string answer)
    {
        past.Answer = answer;
        MainWindow.Announce(Answer);
    }
}
