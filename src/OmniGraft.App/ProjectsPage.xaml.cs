using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The project folders of all accounts, and what opens them.</summary>
internal partial class ProjectsPage : AppPage
{
    private readonly ProjectsModel model;

    /// Replaced by tests, which can't answer a dialog of Windows.
    internal Func<string, string?> AskFolder { get; set; }
    internal Func<string?> AskProgram { get; set; }
    internal Action<Window> OpenDialog { get; set; }

    /// Too narrow for the times beside the name.
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(ProjectsPage));
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    public ProjectsPage(MainModel main)
    {
        DataContext = model = new(main);
        (Title, Wanted, Least) = (Phrase.Of("Projects"), new(960, 680), new(360, 380));
        InitializeComponent();
        Languages.Dress(this);
        TypedText.Keep(SearchBox);
        AskFolder = title => new Microsoft.Win32.OpenFolderDialog { Title = title } is var dialog && dialog.ShowDialog(Host) == true ? dialog.FolderName : null;
        AskProgram = () => new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Choose the editor"), Filter = $"{Phrase.Of("Program (*.exe)")}|*.exe" } is var dialog && dialog.ShowDialog(Host) == true ? dialog.FileName : null;
        OpenDialog = dialog => dialog.ShowDialog();
        Root.SizeChanged += (_, _) => Fit();
        FilterButton.Checked += (_, _) => Fit();
        FilterButton.Unchecked += (_, _) => Fit();
        SearchBox.IsKeyboardFocusWithinChanged += (_, _) => Fit();
        model.PropertyChanged += (_, _) => Fit();
        // An assistant can have worked somewhere else meanwhile.
        IsVisibleChanged += async (_, _) => { if (IsVisible && !model.IsBusy) await (read = model.ReadAsync()); };
        Fit();
    }

    private void Fit()
    {
        var (width, height) = (Root.ActualWidth, Root.ActualHeight);
        var isBeside = width >= 760;
        var isShort = height < 420;
        IsNarrow = width - (isBeside ? 360 : 0) < 480;
        Grid.SetColumn(Pane, isBeside ? 1 : 0);
        Grid.SetRow(Pane, isBeside ? 0 : 1);
        Grid.SetRowSpan(Pane, isBeside ? 2 : 1);
        (Pane.Width, Pane.BorderThickness) = isBeside ? (360, new Thickness(1, 0, 0, 0)) : (double.NaN, new Thickness(0, 1, 0, 0));
        (Bar.MaxHeight, PaneBody.Margin) = isBeside ? (double.PositiveInfinity, new Thickness(20, 18, 20, 20)) : (height * (isShort ? 0.34 : 0.42), isShort ? new Thickness(24, 8, 24, 8) : new Thickness(24, 12, 24, 12));
        // The list needs the lines of the boxes that are rarely used. With much larger text also that of the search.
        FilterButton.Visibility = IsNarrow || isShort ? Visibility.Visible : Visibility.Collapsed;
        var isAsked = FilterButton.IsChecked == true || model.IsFiltered;
        ShowPart.Visibility = IsNarrow && !isAsked ? Visibility.Collapsed : Visibility.Visible;
        Boxes.Visibility = isShort && !isAsked && model.Search.Length == 0 && model.HasSelected && !SearchBox.IsKeyboardFocusWithin ? Visibility.Collapsed : Visibility.Visible;
        SearchBox.Width = Math.Clamp(width - 100, 90, 190);
        (Header.Margin, TitleText.FontSize) = isShort ? (new Thickness(24, 8, 24, 6), 18) : (new Thickness(24, 18, 24, 14), 24);
        // Under the title when they don't fit beside it.
        var isUnder = width - (isBeside ? 360 : 0) < (isShort ? 340 : 400);
        DockPanel.SetDock(Buttons, isUnder ? Dock.Bottom : Dock.Right);
        Buttons.Margin = new(0, isUnder ? isShort ? 4 : 8 : 0, 0, 0);
    }

    private Task read = Task.CompletedTask;
    internal override LeftPage? Noted() => model.IsBusy ? null : model.Noted() with { ShowsFilters = FilterButton.IsChecked == true };
    protected override async Task PutBackAsync(LeftPage left)
    {
        await read;
        if (left.ShowsFilters) FilterButton.IsChecked = true;
        model.PutBack(left, chooses: !IsTouched);
        if (!IsTouched && model.Selected is { } row) List.ScrollIntoView(row);
    }

    public override void NamesChanged() => model.NamesChanged();
    public override void TakeKeyboard() { if (model.Selected is not null) FocusRow(); else GiveKeyboard(SearchBox); }

    private void FocusRow()
    {
        if (model.Selected is not { } row) { SearchBox.Focus(); return; }
        List.UpdateLayout();
        List.ScrollIntoView(row);
        List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem item) GiveKeyboard(item);
    }

    private void Find(object sender, ExecutedRoutedEventArgs e) { Boxes.Visibility = Visibility.Visible; SearchBox.Focus(); SearchBox.SelectAll(); }
    private async void Refresh(object sender, ExecutedRoutedEventArgs e) { if (model.IsBusy) return; await model.ReadAsync(); if (IsActive) MainWindow.Announce(StatusText); }

    private static ProjectPlace Of(object sender) => (ProjectPlace)((FrameworkElement)sender).DataContext;

    private async void OpenEditor(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) await model.OpenEditorAsync(); }
    private async void ShowFolder(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) await model.ShowAsync(); }
    private async void Hide(object sender, RoutedEventArgs e) => await DoAsync(model.HideAsync);
    private async void OpenTerminal(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) await model.TerminalAsync(Of(sender).Row, Of(sender)); }
    private async void OpenOther(object sender, RoutedEventArgs e) { if (model.Other is { } row && HiddenNames.MayShowReal(Host)) await model.TerminalAsync(row, null); }
    private async void Tie(object sender, RoutedEventArgs e) => await DoAsync(() => model.TieAsync(Of(sender)));
    private async void Move(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host) && AskFolder(Phrase.Of("Choose where the project is now")) is { } folder) await DoAsync(() => model.MoveAsync(folder)); }
    private async void Add(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host) && AskFolder(Phrase.Of("Choose a project folder")) is { } folder) await model.AddAsync(folder); }
    private void Details(object sender, RoutedEventArgs e) { if (model.Selected is { } row && HiddenNames.MayShowReal(Host)) OpenDialog(new ProjectDetailsDialog(Host, model, row)); }

    /// Only when the person chose: the list also gets its choice from the model.
    private void EditorChosen(object sender, SelectionChangedEventArgs e)
    {
        if (EditorBox.SelectedValue is not string chosen || chosen == model.EditorFile || model.IsBusy) return;
        // Its list closes first.
        Dispatcher.BeginInvoke(async () =>
        {
            var file = chosen == ProjectsModel.Another ? AskProgram() : chosen;
            if (file is not null) await model.ChooseEditorAsync(file);
            EditorBox.SetCurrentValue(System.Windows.Controls.Primitives.Selector.SelectedValueProperty, model.EditorFile);
        });
    }

    /// The button can be gone afterwards, as the list is made anew, which would leave the keyboard nowhere.
    private async Task DoAsync(Func<Task> work)
    {
        var hadKeyboard = Pane.IsKeyboardFocusWithin;
        await work();
        if (hadKeyboard && IsActive && Keyboard.FocusedElement is null or Window) FocusRow();
    }
}
