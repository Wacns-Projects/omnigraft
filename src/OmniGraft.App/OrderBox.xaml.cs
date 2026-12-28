using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One thing that a menu has, to show or hide and to move.</summary>
internal abstract class OrderLine : Observable
{
    /// What it stands for.
    public abstract object Key { get; }
    public abstract string Label { get; }
    /// It can't be hidden.
    public abstract bool Stays { get; }
    /// Stands there in place of the switch.
    public virtual string StaysText => Phrase.Of("Always shown");
    public abstract bool Shown { get; set; }
    public virtual bool CanHide => !Stays;
    public abstract string Note { get; }
    /// False at the end.
    public abstract bool Move(bool up);

    public bool CanGoUp { get; private set; }
    public bool CanGoDown { get; private set; }
    /// Its name inside a sentence.
    protected virtual string Spoken => Label;
    public string ShowSpoken => Phrase.Of($"Show {Spoken} in the menu");
    public string UpSpoken => Phrase.Of($"Move {Spoken} up");
    public string DownSpoken => Phrase.Of($"Move {Spoken} down");
    /// The search of Settings finds the line by this.
    public override string ToString() => Label;
    public void Again(int at, int of) { (CanGoUp, CanGoDown) = (at > 0, at < of - 1); Changed(""); }
}

/// <summary>What a menu has, in the person's order, each with a switch and two arrows, and the way back to the original order.</summary>
internal abstract partial class OrderBox : UserControl
{
    private readonly ObservableCollection<OrderLine> lines = [];
    private MainModel? model;

    protected OrderBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        List.ItemsSource = lines;
        DataContextChanged += (_, _) => { if (IsVisible) Follow(DataContext as MainModel); else Fill(); };
        // One that isn't on screen isn't kept alive for this. The menu can change it meanwhile.
        IsVisibleChanged += (_, _) => Follow(IsVisible ? DataContext as MainModel : null);
    }

    protected abstract IEnumerable<object> Order(MainModel its);
    protected abstract OrderLine Make(MainModel its, object key);
    protected abstract bool IsOriginal(MainModel its);
    protected abstract void PutBack(MainModel its);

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
        lines.Follow([.. Order(its).Select(k => lines.FirstOrDefault(l => l.Key.Equals(k)) ?? Make(its, k))]);
        for (var i = 0; i < lines.Count; i++) lines[i].Again(i, lines.Count);
        PutBackButton.IsEnabled = !IsOriginal(its);
    }

    private void Up(object sender, RoutedEventArgs e) => Move(sender, up: true);
    private void Down(object sender, RoutedEventArgs e) => Move(sender, up: false);

    private void Move(object sender, bool up)
    {
        var line = (OrderLine)((FrameworkElement)sender).DataContext;
        if (!line.Move(up)) return;
        MovedLine.FocusArrow(List, lines.IndexOf(line), up);
        MainWindow.Tell(List, Phrase.Of($"{line.Label}: place {lines.IndexOf(line) + 1} of {lines.Count}"));
    }

    private void PutBack(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainModel its) return;
        PutBack(its);
        // The button is off now and can't keep the keyboard.
        MovedLine.FocusArrow(List, 0, up: false);
        MainWindow.Tell(List, Phrase.Of("The original order is back"));
    }
}
