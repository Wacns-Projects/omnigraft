using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows one conversation, only to read it.</summary>
internal partial class ChatWindow : Window
{
    private readonly ChatModel model;
    private readonly Action<string> copy;
    /// The window itself chooses a step or prompt, not the person.
    private bool choosing;

    public ChatWindow(ChatModel model, Action<string>? copy = null)
    {
        (this.model, this.copy) = (model, copy ?? Clipboard.SetText);
        DataContext = model;
        InitializeComponent();
        Languages.Dress(this);
        Confirm = text => QuestionBox.Asks(this, $"{text}{(this.model.IsCopySafe ? " " + Phrase.Of("“Resume as a copy” is safe.") : "")}\n\n{Phrase.Of("Resume it anyway?")}", Phrase.Of("Resume in a terminal"));
        ChooseFolder = () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder in which it goes on") };
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        };
        ChooseFile = () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                FileName = ChatExport.NameFor(model.Title), DefaultExt = ".html",
                Filter = $"{Phrase.Of("Web page of the conversation (*.html)")}|*.html|{Phrase.Of("Text of the conversation, without pictures (*.txt)")}|*.txt|{Phrase.Of("Picture of the selected steps (*.png)")}|*.png",
            };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        Title = $"{model.Title} - OmniGraft";
        GrowingWindow.Follow(this, Root, () => new(Math.Max(360, 240 * TextSize.Scale), Math.Max(360, 240 * TextSize.Scale)));
        Width = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Root.SizeChanged += (_, _) => (Head.MaxHeight, Foot.MaxHeight, FindBox.Width) = (Math.Max(80, Root.ActualHeight * 0.4), Math.Max(50, Root.ActualHeight * 0.25), Math.Clamp(Root.ActualWidth - 110, 100, 200));
        Root.SizeChanged += (_, _) =>
        {
            var isWide = Root.ActualWidth >= 480;
            PlaceButtons();
            ResumeText.Margin = new(isWide ? 100 : 0, 2, 0, 6);
        };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is "" or nameof(ChatModel.HelpersText)) PlaceButtons();
            if (e.PropertyName is "") ShowRows();
            // Windows tells a screen reader only when asked to. How far the reading is would be too much.
            else if (e.PropertyName is nameof(ChatModel.Problem) && model.Problem.Length > 0) MainWindow.Announce(ProblemText);
            else if (e.PropertyName is nameof(ChatModel.Lost) && model.Lost.Length > 0) MainWindow.Announce(LostText);
            else if (e.PropertyName is nameof(ChatModel.HelpersProblem) && model.HelpersProblem.Length > 0) MainWindow.Announce(HelpersProblemText);
        };
        model.Seen = Seen;
        model.Answered += () => MainWindow.Announce(FoundText);
        model.Moved += (row, place) => Go(row, place, List.IsKeyboardFocusWithin || Keyboard.FocusedElement is null || Keyboard.FocusedElement == this);
        Loaded += async (_, _) =>
        {
            List.Focus();
            await model.ReadAsync();
        };
        // A file that is being written would be cut off, and a dialog that stays would go with its owner without being asked.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (isSaving || OwnedWindows.Cast<Window>().Any(Covered.Is));
        Closed += (_, _) => model.Close();
    }

    /// Another clock was chosen. What is chosen stays, though the prompts are written anew.
    public void TimesChanged()
    {
        choosing = true;
        model.TimesChanged();
        GoToBox.SelectedItem = model.PromptOf(model.Selected);
        choosing = false;
        helpers?.TimesChanged();
        files?.TimesChanged();
    }

    public Chat Chat => model.Chat;
    /// Shows a helper agent, which is read in a window of its own.
    public Action<Chat, string, StepPlace?> OpenChat { get; init; } = (_, _, _) => { };

    private HelpersWindow? helpers;

    private void OpenOther(object sender, RoutedEventArgs e) => OpenChat(((OtherChat)((FrameworkElement)sender).DataContext).Chat, "", null);
    private void GoToEarlier(object sender, RoutedEventArgs e) => GoToEarlier((StepRow)((FrameworkElement)sender).DataContext);
    private async void GoToEarlier(StepRow row) { if (row.Earlier is { } earlier) await model.GoAsync(earlier.Step.Place); }

    private void ShowHelpers(object sender, RoutedEventArgs e) => ShowHelpers(model.Helpers);
    private void OpenHelpers(object sender, RoutedEventArgs e) => OpenHelpers((StepRow)((FrameworkElement)sender).DataContext);

    private void OpenHelpers(StepRow row)
    {
        if (row.Helpers.Count == 1) OpenChat(row.Helpers[0], "", null);
        else if (row.Helpers.Count > 1) ShowHelpers(row.Helpers);
    }

    private void ShowHelpers(IReadOnlyList<Chat> its)
    {
        // Another choice, or the conversation was read again.
        helpers?.Close();
        helpers = new(model.ListHelpers(its)) { Owner = this, OpenChat = OpenChat };
        helpers.Closed += (sender, _) => { if (helpers == sender) helpers = null; };
        helpers.Show();
    }
    public Task ShowAsync(string words, StepPlace? place) => model.ShowAsync(words, place);

    internal static IEnumerable<T> Parts<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var inside in Parts<T>(child)) yield return inside;
        }
    }

    private ScrollViewer? Scroller => Parts<ScrollViewer>(List).FirstOrDefault();
    private ListBoxItem? Item(StepRow row) => List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem;

    /// The chosen row, or the first one on screen when that was scrolled out of sight.
    private StepRow? Seen()
    {
        if (Scroller is not { } scroller) return model.Selected;
        var rows = Parts<ListBoxItem>(scroller).Where(i => i.IsVisible && i.TranslatePoint(default, scroller).Y is var top && top < scroller.ViewportHeight - 1 && top + i.ActualHeight > 1)
            .Select(i => i.DataContext).OfType<StepRow>().ToList();
        return model.Selected is { } chosen && rows.Contains(chosen) ? chosen : rows.MinBy(r => r.Number) ?? model.Selected;
    }

    /// Other steps are shown, or the conversation was read again. The place and the keyboard stay as near as they can.
    private void ShowRows()
    {
        if (List.ItemsSource == model.Rows) return;
        var (held, at) = (List.IsKeyboardFocusWithin, model.Selected is null ? null : Seen());
        choosing = true;
        List.ItemsSource = model.Rows;
        choosing = false;
        if (at is not null && model.Rows.Count > 0) Go(model.Rows.FirstOrDefault(r => r.Number >= at.Number) ?? model.Rows[^1], null, held);
        else if (held) List.Focus();
        LookAtPictures();
    }

    private void Go(StepRow row, StepPlace? place, bool focus)
    {
        // New rows have no place yet, and the list would scroll to this one later, when the person may be elsewhere.
        List.UpdateLayout();
        List.SelectedItem = row;
        List.ScrollIntoView(row);
        List.UpdateLayout();
        if (Item(row) is not { } item || Scroller is not { } scroller) return;
        // At the top, so that what follows can be read too.
        scroller.ScrollToVerticalOffset(scroller.VerticalOffset + item.TranslatePoint(default, scroller).Y);
        List.UpdateLayout();
        if (place is { } at) MarkWords(item, at);
        if (focus) item.Focus();
    }

    /// Selects the words in the whole text, and scrolls to them.
    private void MarkWords(ListBoxItem item, StepPlace place)
    {
        foreach (var box in Parts<TextBox>(item))
        {
            if (box.DataContext is not StepText text || text.Step.Place != place || ChatModel.Mark(box.Text, model.Words) is not { } mark) continue;
            box.Select(mark.Start, mark.Length);
            box.ScrollToLine(Math.Max(0, box.GetLineIndexFromCharacterIndex(mark.Start)));
            List.UpdateLayout();
            FoundWords.Show(box, mark.Start, mark.Length);
            if (box.GetRectFromCharacterIndex(mark.Start) is { IsEmpty: false } where) box.BringIntoView(where);
        }
    }

    private void ChooseStep(object sender, SelectionChangedEventArgs e)
    {
        if (choosing || e.OriginalSource != List) return;
        // It was about the steps chosen before. An answer about the terminal stays.
        if (aboutSteps) Status.Text = "";
        // The one chosen last, when there are several.
        model.Selected = e.AddedItems.Count > 0 ? (StepRow)e.AddedItems[^1]! : List.SelectedItem as StepRow ?? model.Selected;
        choosing = true;
        GoToBox.SelectedItem = model.PromptOf(model.Selected);
        choosing = false;
    }

    private async void GoToPrompt(object sender, SelectionChangedEventArgs e)
    {
        if (!choosing && GoToBox.SelectedItem is PromptChoice prompt) await model.GoAsync(prompt.Row.Step.Place);
    }

    /// The prompt that is chosen already, to go back to it after scrolling. The box itself tells only of another one.
    private async void GoToSamePrompt(object sender, RoutedEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(GoToBox, (DependencyObject)e.OriginalSource) is ComboBoxItem { DataContext: PromptChoice prompt } && prompt == GoToBox.SelectedItem as PromptChoice)
            await model.GoAsync(prompt.Row.Step.Place);
    }

    private async void ToggleRow(object sender, RoutedEventArgs e) => await ToggleAsync((StepRow)((FrameworkElement)sender).DataContext, enter: false);

    private async Task ToggleAsync(StepRow row, bool enter)
    {
        await model.ToggleAsync(row);
        List.UpdateLayout();
        if (Item(row) is not { } item) return;
        if (row.Answer.Length > 0 && Parts<TextBlock>(item).FirstOrDefault(t => t.Name == "AnswerText") is { } answer) MainWindow.Announce(answer);
        // Where the arrow keys can select a part. Escape goes back to the step.
        if (enter && row.IsOpen && item.IsKeyboardFocusWithin) Parts<TextBox>(item).OrderBy(b => b.DataContext is StepText { HasMore: true } ? 0 : 1).FirstOrDefault(b => b.IsVisible)?.Focus();
    }

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (GoToBox.IsDropDownOpen && e.Key == Key.Enter) GoToSamePrompt(this, e);
        if (e.Handled || GoToBox.IsDropDownOpen) return;
        var (keys, item) = (e.KeyboardDevice.Modifiers, e.OriginalSource as ListBoxItem);
        switch (KeyTip.Of(this).Pressed(e))
        {
            case KeyAction.Find:
                e.Handled = true;
                FindBox.BringIntoView();
                FindBox.Focus();
                FindBox.SelectAll();
                break;
            case (KeyAction.NextPlace or KeyAction.PreviousPlace) and var to:
                e.Handled = true;
                await model.StepAsync(back: to == KeyAction.PreviousPlace);
                break;
            case (KeyAction.NextMessage or KeyAction.PreviousMessage) and var to:
                e.Handled = true;
                await model.GoToPromptAsync(back: to == KeyAction.PreviousMessage);
                FocusStep();
                break;
            case KeyAction.Refresh:
                e.Handled = true;
                await model.ReadAsync();
                break;
        }
        if (e.Handled) return;
        switch (e.Key)
        {
            case Key.Enter when keys is ModifierKeys.None or ModifierKeys.Shift && FindBox.IsKeyboardFocusWithin:
                e.Handled = true;
                await model.StepAsync(back: keys == ModifierKeys.Shift);
                break;
            case Key.Escape when keys == ModifierKeys.None && (FindBox.IsKeyboardFocusWithin || e.OriginalSource is TextBox { DataContext: StepText }):
                e.Handled = true;
                FocusStep();
                break;
            case Key.Enter when keys == ModifierKeys.Control && item?.DataContext is StepRow { Helpers.Count: > 0 } starter:
                e.Handled = true;
                OpenHelpers(starter);
                break;
            case Key.Enter when keys == ModifierKeys.Control && item?.DataContext is StepRow { Earlier: not null } again:
                e.Handled = true;
                GoToEarlier(again);
                break;
            case Key.Enter when keys == ModifierKeys.None && item?.DataContext is StepRow row:
                e.Handled = true;
                await ToggleAsync(row, enter: true);
                break;
            case Key.Down or Key.PageDown or Key.Up or Key.PageUp when keys == ModifierKeys.None && item is not null:
                e.Handled = ScrollWithin(item, e.Key);
                break;
        }
    }

    private void FocusStep()
    {
        if (model.Selected is { } row && model.Rows.Contains(row))
        {
            List.ScrollIntoView(row);
            List.UpdateLayout();
            if (Item(row)?.Focus() == true) return;
        }
        List.Focus();
    }

    /// The arrow keys would jump over the rest of a step that is higher than the window.
    internal bool ScrollWithin(ListBoxItem item, Key key)
    {
        if (Scroller is not { } scroller) return false;
        var (top, page) = (item.TranslatePoint(default, scroller).Y, key is Key.PageDown or Key.PageUp);
        var rest = key is Key.Down or Key.PageDown ? top + item.ActualHeight - scroller.ViewportHeight : top;
        if (key is Key.Down or Key.PageDown ? rest <= 1 : rest >= -1) return false;
        var step = page ? scroller.ViewportHeight * 0.9 : 48;
        scroller.ScrollToVerticalOffset(scroller.VerticalOffset + Math.Clamp(rest, -step, step));
        return true;
    }

    /// A text keeps the wheel even at its end, and the list would seem stuck.
    private void PassWheelOn(object sender, MouseWheelEventArgs e)
    {
        var box = (TextBox)sender;
        if (e.Delta > 0 ? box.VerticalOffset > 0 : box.VerticalOffset < box.ExtentHeight - box.ViewportHeight - 0.5) return;
        e.Handled = true;
        Scroller?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private void LookAtPictures(object sender, ScrollChangedEventArgs e)
    {
        // The box of a long text scrolls too.
        if (e.OriginalSource == Scroller) LookAtPictures();
    }

    private bool looking;

    /// Later, when the rows have their place.
    private void LookAtPictures()
    {
        if (looking) return;
        looking = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, async () =>
        {
            looking = false;
            if (Scroller is not { } scroller) return;
            var seen = Parts<ListBoxItem>(scroller).Where(i => i.IsVisible && i.DataContext is StepRow { IsPicture: true }
                && i.TranslatePoint(default, scroller).Y is var top && top < scroller.ViewportHeight && top + i.ActualHeight > 0).Select(i => (StepRow)i.DataContext).ToList();
            await model.SeeAsync(seen);
        });
    }

    private async void FindNext(object sender, RoutedEventArgs e) => await model.StepAsync();
    private async void FindPrevious(object sender, RoutedEventArgs e) => await model.StepAsync(back: true);

    private async void CopySteps(object sender, RoutedEventArgs e)
    {
        var rows = List.SelectedItems.Cast<StepRow>().ToList();
        if (rows.Count == 0) { Say(Phrase.Of("Select a step first.")); return; }
        try
        {
            copy(await model.CopyAsync(rows));
            Say(rows.Count == 1 ? Phrase.Of("Copied.") : Phrase.Count(rows.Count, $"Copied 1 step.", $"Copied {Numbers.Count(rows.Count):count} steps."));
        }
        // The clipboard can be in use, and a record can be gone or damaged.
        catch (Exception problem)
        {
            Say(Problem.Describe(problem, Phrase.Of("The text couldn’t be copied. Another app may be using the clipboard.")));
        }
    }

    private void ShowMore(object sender, RoutedEventArgs e)
    {
        StepLinkItem.IsEnabled = model.CanLink && model.Selected is not null;
        var menu = MoreButton.ContextMenu;
        (menu.PlacementTarget, menu.Placement, menu.IsOpen) = (MoreButton, PlacementMode.Top, true);
    }

    // Popups don't inherit the scale of the window they belong to.
    private void ScaleMenu(object sender, RoutedEventArgs e) => ((ContextMenu)sender).LayoutTransform = Root.LayoutTransform;

    private async void CopyLink(object sender, RoutedEventArgs e) => CopyText(await model.LinkAsync(toStep: false), Phrase.Of("Copied the link."));
    private async void CopyStepLink(object sender, RoutedEventArgs e) => CopyText(await model.LinkAsync(toStep: true), Phrase.Of("Copied the link to the step."));
    private void CopyId(object sender, RoutedEventArgs e) => CopyText(Chat.Id, Phrase.Of("Copied the ID."));
    private void CopyPath(object sender, RoutedEventArgs e) => CopyText(Chat.File, Phrase.Of("Copied the file path."));

    private void CopyText(string? text, string done)
    {
        if (text is null) { Say(Phrase.Of("There can’t be a link to this step, because its part of the conversation isn’t there any more.")); return; }
        try { copy(text); Say(done); }
        catch (Exception problem) { Say(Problem.Describe(problem, Phrase.Of("It couldn’t be copied. Another app may be using the clipboard."))); }
    }

    internal Func<string?> ChooseFile { get; set; }
    internal Func<string?> ChooseFolder { get; set; }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (ChooseFile() is { } path) await SaveAsync(path);
    }

    private bool isSaving;

    internal async Task SaveAsync(string path)
    {
        if (ChatExport.IsPicture(path)) { await SavePictureAsync(path); return; }
        var saved = false;
        var progress = new Progress<double>(part => { if (!saved) (aboutSteps, Status.Text) = (false, Phrase.Of($"Saving: {$"{Math.Floor(part * 100):0}%"}")); });
        isSaving = true;
        var answer = await model.SaveAsync(path, progress);
        (saved, isSaving) = (true, false);
        Say(answer, steps: false);
    }

    private async Task SavePictureAsync(string path)
    {
        var rows = List.SelectedItems.Cast<StepRow>().ToList();
        if (rows.Count == 0) { Say(Phrase.Of("Select the steps for the picture first.")); return; }
        // Far more than fits, and each could have a picture to load.
        if (rows.Count > 200 || ChatExport.Draw(this, await model.WithPicturesAsync(rows)) is not { } picture) { Say(Phrase.Of("That is too much for one picture. Select fewer steps, or save a web page.")); return; }
        try
        {
            Picture.Save(picture, path);
            Say($"{Phrase.Of("Saved.")} {ChatModel.Secrets}");
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { Say(Problem.Describe(problem, Phrase.Of("The picture couldn’t be saved."))); }
    }

    /// Whether to go on although there is something to know first.
    internal Func<string, bool> Confirm { get; set; }

    private async void Resume(object sender, RoutedEventArgs e) => Say(await model.ResumeAsync(Confirm), steps: false);
    /// A chat of our own with it. The main window has those.
    public Action<Chat> GoOn { get; init; } = _ => { };
    private void GoOnHere(object sender, RoutedEventArgs e) => GoOn(model.Chat);
    private async void ResumeAsLister(object sender, RoutedEventArgs e) => Say(await model.ResumeAsync(Confirm, asLister: true), steps: false);
    private async void ResumeCopy(object sender, RoutedEventArgs e) => Say(await model.ResumeCopyAsync(), steps: false);
    private async void ResumeElsewhere(object sender, RoutedEventArgs e) { if (ChooseFolder() is { } folder) Say(await model.ResumeAsync(Confirm, folder), steps: false); }
    private async void HandOver(object sender, RoutedEventArgs e) => await HandOverAsync(its => new HandOverDialog(this, its, copy).ShowDialog());

    /// It can have gone on since it was read, such as in a window that was left open.
    internal async Task HandOverAsync(Action<HandOverModel> show)
    {
        if (!model.CanHandOver) return;
        await model.ReadAsync();
        if (IsVisible && !Covered.Is(this) && model.CanHandOver && model.Problem.Length == 0) show(model.HandOver());
    }
    private async void CopyCommand(object sender, RoutedEventArgs e) => Say(await model.CopyResumeAsync(copy), steps: false);

    private bool aboutSteps;

    private void Say(string text, bool steps = true)
    {
        aboutSteps = steps;
        Status.Text = text;
        MainWindow.Announce(Status);
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}

/// <summary>Marks found words in a box. The box shows its own selection only once it had the keyboard, which stays in Find.</summary>
internal sealed class FoundWords : Adorner
{
    private readonly TextBox box;
    private readonly (int Start, int End) words;

    private FoundWords(TextBox box, int start, int length) : base(box)
    {
        (this.box, words, IsHitTestVisible, IsClipEnabled) = (box, (start, start + length), false, true);
        SetResourceReference(Control.BorderBrushProperty, "AccentFillColorDefaultBrush");
        // The list uses the box for another step, or the text is closed.
        box.TextChanged += Leave;
        box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Draw));
    }

    public static void Show(TextBox box, int start, int length)
    {
        if (AdornerLayer.GetAdornerLayer(box) is not { } layer) return;
        foreach (var old in layer.GetAdorners(box)?.OfType<FoundWords>() ?? []) old.Leave(box, null);
        layer.Add(new FoundWords(box, start, length));
    }

    private void Draw(object sender, RoutedEventArgs e) => InvalidateVisual();

    private void Leave(object sender, RoutedEventArgs? e)
    {
        box.TextChanged -= Leave;
        box.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Draw));
        (Parent as AdornerLayer ?? VisualTreeHelper.GetParent(this) as AdornerLayer)?.Remove(this);
    }

    protected override void OnRender(DrawingContext draw)
    {
        if (words.End > box.Text.Length || GetValue(Control.BorderBrushProperty) is not Brush brush) return;
        var (from, to) = (box.GetRectFromCharacterIndex(words.Start), box.GetRectFromCharacterIndex(words.End));
        if (from.IsEmpty || to.IsEmpty) return;
        // Words that go on in the next line are marked up to the edge.
        var width = Math.Abs(to.Top - from.Top) < 1 ? to.Left - from.Left : box.ActualWidth - from.Left - 12;
        var place = width < 0 ? new Rect(from.Left + width, from.Top, -width, from.Height) : new Rect(from.Left, from.Top, width, from.Height);
        if (place.Top < 0 || place.Bottom > box.ActualHeight) return;
        var fill = brush.Clone();
        fill.Opacity = 0.3;
        draw.DrawRectangle(fill, new(brush, 1), place);
    }
}
