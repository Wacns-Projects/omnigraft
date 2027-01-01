using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Connected tools, skills, plugins, hooks and instructions of all accounts.</summary>
internal partial class ToolsPage : AppPage
{
    private readonly ToolsModel model;

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string, bool> Confirm { get; set; }
    internal Action<Window> OpenDialog { get; set; }

    /// Too narrow for the accounts beside the name.
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(ToolsPage));
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    public ToolsPage(MainModel main)
    {
        DataContext = model = new(main);
        (Title, Wanted, Least) = (Phrase.Of("Tools and skills"), new(960, 680), new(360, 380));
        InitializeComponent();
        Languages.Dress(this);
        TypedText.Keep(SearchBox);
        Confirm = text => QuestionBox.Asks(Host, text);
        OpenDialog = dialog => dialog.ShowDialog();
        Root.SizeChanged += (_, _) => Fit();
        FilterButton.Checked += (_, _) => Fit();
        FilterButton.Unchecked += (_, _) => Fit();
        SearchBox.IsKeyboardFocusWithinChanged += (_, _) => Fit();
        model.PropertyChanged += (_, _) => Fit();
        // They can have changed in the app meanwhile, or accounts were added.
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
        AccountPart.Visibility = KindPart.Visibility = IsNarrow && FilterButton.IsChecked != true && !model.IsFiltered ? Visibility.Collapsed : Visibility.Visible;
        Boxes.Visibility = isShort && FilterButton.IsChecked != true && !model.IsFiltered && model.Search.Length == 0 && model.HasSelected && !SearchBox.IsKeyboardFocusWithin ? Visibility.Collapsed : Visibility.Visible;
        // In a low window the list needs the room, and the menu of Add has it instead.
        OthersPart.Visibility = model.HasOthers && (!isShort && (!IsNarrow || height >= 600) || FilterButton.IsChecked == true) ? Visibility.Visible : Visibility.Collapsed;
        OthersText.Visibility = IsNarrow ? Visibility.Collapsed : Visibility.Visible;
        OthersButton.Content = IsNarrow ? model.OthersButton : Phrase.Of("Their _files and memory…");
        DockPanel.SetDock(OthersButton, IsNarrow ? Dock.Left : Dock.Right);
        SearchBox.Width = Math.Clamp(width - 100, 90, 190);
        (Header.Margin, TitleText.FontSize) = isShort ? (new Thickness(24, 8, 24, 6), 18) : (new Thickness(24, 18, 24, 14), 24);
        // Under the title when they don't fit beside it.
        var isUnder = width - (isBeside ? 360 : 0) < (isShort ? 400 : 480);
        DockPanel.SetDock(Buttons, isUnder ? Dock.Bottom : Dock.Right);
        Buttons.Margin = new(0, isUnder ? isShort ? 4 : 8 : 0, 0, 0);
    }

    private Task read = Task.CompletedTask;
    internal override LeftPage? Noted() => model.IsBusy || model.HoldsBack ? null : model.Noted() with { ShowsFilters = FilterButton.IsChecked == true };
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

    private static ToolPlace Of(object sender) => (ToolPlace)((FrameworkElement)sender).DataContext;

    private async void SwitchPlace(object sender, RoutedEventArgs e) => await DoAsync(() => model.SwitchAsync(Of(sender)));
    private async void EditPlace(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) await model.OpenAsync(Of(sender), edits: true); }
    private async void ShowPlace(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) await model.OpenAsync(Of(sender), edits: false); }
    private async void TestPlace(object sender, RoutedEventArgs e) => await model.TestAsync(Of(sender));
    private async void LookPlace(object sender, RoutedEventArgs e)
    {
        var place = Of(sender);
        if (await model.LookAsync(place) is { } update && IsVisible) OpenDialog(new SkillUpdateDialog(Host, model, place, update));
    }
    private async void UpdatePlace(object sender, RoutedEventArgs e)
    {
        var place = Of(sender);
        if (Confirm(Phrase.Of($"Update “{HiddenNames.Own(place.Tool.Name)}” of {place.Name}? A plugin can bring hooks and programs that run with your rights, and its maker decides what the new version does."))) await DoAsync(() => model.UpdatePluginAsync(place));
    }
    private async void PutBack(object sender, RoutedEventArgs e) => await DoAsync(model.PutBackAsync);

    private async void RemovePlace(object sender, RoutedEventArgs e)
    {
        var place = Of(sender);
        var name = HiddenNames.Own(place.Tool.Name);
        if (!Confirm(place.Tool.Kind is ToolKind.Skill or ToolKind.Command or ToolKind.Agent ? Phrase.Of($"Move “{name}” of {place.Name} to the Recycle Bin?") : Phrase.Of($"Remove “{name}” from {place.Name}? Other accounts keep it."))) return;
        await DoAsync(() => model.RemoveAsync(place));
        if (AnswerText.IsVisible && IsActive) MainWindow.Announce(AnswerText);
    }

    /// The button is gone afterwards, as the list is made anew, which would leave the keyboard nowhere.
    private async Task DoAsync(Func<Task> work)
    {
        var hadKeyboard = Pane.IsKeyboardFocusWithin;
        await work();
        if (hadKeyboard && IsActive && Keyboard.FocusedElement is null or Window) FocusRow();
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        if (!model.CanAdd) return;
        var menu = AddMenu();
        (menu.PlacementTarget, menu.Placement) = (AddButton, PlacementMode.Bottom);
        menu.IsOpen = true;
    }

    internal ContextMenu AddMenu()
    {
        var menu = new ContextMenu { LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale) };
        void Item(string words, Func<Window> dialog, bool isEnabled = true)
        {
            var item = new MenuItem { Header = words, IsEnabled = isEnabled };
            item.Click += (_, _) => OpenDialog(dialog());
            menu.Items.Add(item);
        }
        Item(Phrase.Of("_Tool, skill, command or hook…"), () => new AddToolDialog(Host, model));
        Item(Phrase.Of("_Skill from the internet…"), () => new SkillFinderDialog(Host, model));
        Item(Phrase.Of("Several _commands as one…"), () => new CombineDialog(Host, model), model.Combiners.Count > 0);
        menu.Items.Add(new Separator());
        Item(Phrase.Of("Sa_ved sets…"), () => new ToolSetsDialog(Host, model));
        if (!model.HasOthers || OthersPart.Visibility == Visibility.Visible) return menu;
        var others = new MenuItem { Header = Phrase.Of("_Files and memory of other assistants…") };
        others.Click += ShowOthers;
        menu.Items.Add(others);
        return menu;
    }
    private void ShowOthers(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(Host)) OpenDialog(new AssistantFilesDialog(Host, model.Main)); }
    private void CopyMissing(object sender, RoutedEventArgs e)
    {
        var sources = model.CopySources;
        if (sources.Count > 0) OpenDialog(new CopyToolsDialog(Host, model, sources.FirstOrDefault(r => Figures.KeyOf(r.Account) == model.Account) ?? sources[0], null));
    }
    private void CopyOne(object sender, RoutedEventArgs e) { if (model.CopyFrom is { } from) OpenDialog(new CopyToolsDialog(Host, model, from.Row, from.Tool)); }
}
