using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>One page of the menu, to show or hide and to move.</summary>
internal sealed class PageLine(MainModel model, Place page) : Observable
{
    public Place Page => page;
    public string Label => MenuPages.Label(page);
    public bool Stays => MenuPages.Stays(page);
    private bool IsOff => !MenuPages.IsThere(model.Settings, page);
    /// One that is turned off with its feature isn't in the menu, whatever is chosen here.
    public bool Shown { get => !IsOff && !MenuPages.IsHidden(model.Settings, page); set => model.ShowPage(page, value); }
    public bool CanHide => !Stays && !IsOff;
    public string Note => IsOff ? "Turned off by Show conversations, in the category Conversations"
        : page == Place.Agents && !Shown ? "While it is hidden, the menu doesn’t say how many sessions wait for you" : "";
    public bool CanGoUp => MenuPages.Order(model.Settings)[0] != page;
    public bool CanGoDown => MenuPages.Order(model.Settings)[^1] != page;
    public string ShowSpoken => $"Show {Label} in the menu";
    public string UpSpoken => $"Move {Label} up";
    public string DownSpoken => $"Move {Label} down";
    /// The search of Settings finds the line by this.
    public override string ToString() => Label;
    public void Again() => Changed("");
}

/// <summary>The pages of the menu, in its order.</summary>
internal partial class PagesBox : UserControl
{
    private readonly ObservableCollection<PageLine> lines = [];
    private MainModel? model;

    public PagesBox()
    {
        InitializeComponent();
        List.ItemsSource = lines;
        DataContextChanged += (_, _) => { if (IsVisible) Follow(DataContext as MainModel); else Fill(); };
        // A page that isn't on screen isn't kept alive for this. The menu can change it meanwhile.
        IsVisibleChanged += (_, _) => Follow(IsVisible ? DataContext as MainModel : null);
    }

    private void Follow(MainModel? its)
    {
        if (model is not null) model.PropertyChanged -= Look;
        model = its;
        if (its is null) return;
        its.PropertyChanged += Look;
        Fill();
    }

    private void Look(object? sender, PropertyChangedEventArgs e) { if (string.IsNullOrEmpty(e.PropertyName)) Fill(); }

    private void Fill()
    {
        if (DataContext is not MainModel its) return;
        lines.Follow([.. MenuPages.Order(its.Settings).Select(p => lines.FirstOrDefault(l => l.Page == p) ?? new PageLine(its, p))]);
        foreach (var line in lines) line.Again();
    }

    internal FoundSetting SettingOf(SettingCategory category, Place page) => new(category, "", new() { Text = MenuPages.Label(page) }, lines.First(l => l.Page == page));

    private void Up(object sender, RoutedEventArgs e) => Move(sender, up: true);
    private void Down(object sender, RoutedEventArgs e) => Move(sender, up: false);

    private void Move(object sender, bool up)
    {
        var line = (PageLine)((FrameworkElement)sender).DataContext;
        if (DataContext is not MainModel its || !its.MovePage(line.Page, up, MenuPages.Order(its.Settings))) return;
        MovedLine.FocusArrow(List, lines.IndexOf(line), up);
        MainWindow.Tell(List, $"{line.Label}: place {lines.IndexOf(line) + 1} of {lines.Count}");
    }
}
