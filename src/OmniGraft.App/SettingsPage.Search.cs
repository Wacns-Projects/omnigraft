using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// The search above the categories.
internal partial class SettingsPage
{
    /// Long enough to find it with the eyes.
    internal static TimeSpan FrameStays { get; set; } = TimeSpan.FromSeconds(2.5);

    private FindList results = null!;
    private Action? goes;
    private DispatcherTimer? frame;

    private void StartSearch() => results = new(SearchBox, Results, line => line.Go());

    /// What was found can have a name in it, and what was typed can be one.
    public override void NamesChanged()
    {
        if (HiddenNames.Hides) { SearchBox.Clear(); results.Show([], null); FoundText.Text = ""; }
        HelpPart.LogProblem.Text = HiddenNames.Said(HelpPart.LogProblem.Text, Phrase.Of("The log couldn’t be shown."));
        HelpPart.ProjectText.Text = HiddenNames.Said(HelpPart.ProjectText.Text, Phrase.Of("The page couldn’t be opened."));
        SearchChanged(this, null);
    }

    private bool IsSearching => TypedWords.Of(SearchBox.Text).Count > 0;

    internal IReadOnlyList<(FoundSetting Setting, string Why, int Rank)> Find(string text)
    {
        TrayIconBox.Offer(model);
        return SettingFinder.Find(Categories.Children.OfType<SettingCategory>(), text);
    }

    internal FoundLine Line((FoundSetting Setting, string Why, int Rank) found, string before = "") =>
        new(found.Setting.Category.Icon, found.Setting.Name, before + found.Setting.Place, () => Go(found.Setting)) { Why = found.Why };

    private void SearchChanged(object sender, TextChangedEventArgs? e)
    {
        // The box can say this while the page is still being made.
        if (results is null) return;
        ShowSearch();
        if (!IsSearching) return;
        var text = SearchBox.Text.Trim();
        var lines = Find(text).Select(f => Line(f)).ToList();
        (FoundText.Text, FoundHelp.Visibility) = lines.Count switch
        {
            0 => (Phrase.Of($"No setting fits “{text}”."), Visibility.Visible),
            _ => (Phrase.Count(lines.Count, $"1 setting", $"{Numbers.Count(lines.Count):count} settings"), Visibility.Collapsed),
        };
        results.Show(lines, lines.Count == 0 ? $"{FoundText.Text} {FoundHelp.Text}" : FoundText.Text + ".");
    }

    /// The results stand in place of the settings. No category is chosen meanwhile, so each of them can be clicked to leave the search.
    private void ShowSearch()
    {
        Found.Visibility = IsSearching ? Visibility.Visible : Visibility.Collapsed;
        Scroller.Visibility = IsSearching ? Visibility.Collapsed : Visibility.Visible;
        CategoryChoice.Visibility = IsNarrow && !IsSearching ? Visibility.Visible : Visibility.Collapsed;
        CategoryList.SelectedItem = IsSearching ? null : chosen;
    }

    private void FindSetting(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void CanLeaveSearch(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = SearchBox.Text.Length > 0;

    private void LeaveSearch(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    /// Opens its category with the setting on screen, the keyboard on its control and a frame around it for a moment.
    internal void Go(FoundSetting setting)
    {
        SearchBox.Clear();
        Choose(setting.Category);
        UpdateLayout();
        var line = setting.Item is null ? setting.Line : AccountsPage.Parts(setting.Category).OfType<SettingLine>().First(l => l.DataContext == setting.Item);
        if (line.Named is Unfold more) { more.IsChecked = true; UpdateLayout(); }
        // Not at the very edge, so that its heading or its neighbours show where it is.
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + line.TranslatePoint(default, Scroller).Y - Math.Max(0, (Scroller.ViewportHeight - line.ActualHeight) / 3));
        UpdateLayout();
        // One that is off can't take the keyboard. Then it goes where it goes when the page opens, and the setting is told.
        if (!(line.Named is { Focusable: true, IsEnabled: true, IsVisible: true } control && control.Focus()) && !line.MoveFocus(new(FocusNavigationDirection.First))) TakeKeyboard();
        if (!line.IsKeyboardFocusWithin) MainWindow.Tell(SearchBox, setting.Name);
        goes?.Invoke();
        line.IsFound = true;
        frame = new() { Interval = FrameStays };
        var its = frame;
        goes = () => { its.Stop(); line.IsFound = false; };
        frame.Tick += (_, _) => goes();
        frame.Start();
    }

    /// Where a how-to page leads: a setting by its name, or another page.
    private void Lead(HowTo its)
    {
        if (its.Setting is { } name) Go(SettingFinder.All(Categories.Children.OfType<SettingCategory>()).First(s => s.Key == name && s.Category != HowTo));
        else model.GoToPage?.Invoke(its.Place);
    }

    /// The help, with one of its pages open.
    internal void ShowHowTo(HowTo? its)
    {
        if (its is not null && SettingFinder.All([HowTo]).FirstOrDefault(s => s.Key == its.Title) is { } found) Go(found);
        else GoTo(HowTo);
    }

    internal void OpenInfo(string name)
    {
        var its = SettingFinder.All(Categories.Children.OfType<SettingCategory>()).First(s => s.Key == name);
        Go(its);
        its.Line.ShowInfo();
    }

    private void ShowKeys(object sender, RoutedEventArgs e) => new KeysDialog(model) { Owner = Host }.ShowDialog();
}
