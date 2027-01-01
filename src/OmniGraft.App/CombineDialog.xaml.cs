using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A command that can be a part of a new one.</summary>
internal sealed class PromptPart(Tool tool, AccountRow row)
{
    public Tool Tool => tool;
    /// The same command can be a part twice, and each has its own place.
    public PromptPart Again() => new(tool, row);
    public string Spoken { get; } = $"{HiddenNames.Own(tool.Name)} ({row.FullName})";
    public string UpSpoken => $"{Phrase.Of("Earlier")}{Phrase.Comma}{Spoken}";
    public string DownSpoken => $"{Phrase.Of("Later")}{Phrase.Comma}{Spoken}";
    public string RemoveSpoken => $"{Phrase.Of("Remove", "a button")}{Phrase.Comma}{Spoken}";
    public override string ToString() => Spoken;
}

/// <summary>Makes one command of several, in the order the person puts them.</summary>
internal partial class CombineDialog : Window
{
    private readonly ToolsModel model;
    private bool busy, isWhole;
    private int reading;
    internal ObservableCollection<PromptPart> Taken { get; } = [];
    /// The preview as it was last asked for.
    internal Task Shown { get; private set; } = Task.CompletedTask;

    public CombineDialog(Window? owner, ToolsModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What was typed and chosen stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (busy || Taken.Count > 0 || NameBox.Text.Length + WhatBox.Text.Length > 0);
        List.ItemsSource = Taken;
        Taken.CollectionChanged += (_, _) => Shown = ShowAsync();
        ToBox.ItemsSource = model.Combiners;
        ToBox.SelectedItem = model.Combiners.FirstOrDefault(r => Figures.KeyOf(r.Account) == model.Account) ?? model.Combiners.FirstOrDefault();
        Fit();
    }

    private void ToChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ToBox.SelectedItem is not AccountRow to) return;
        var parts = model.PartsFor(to);
        // Those of another app can't be read by this one.
        foreach (var other in Taken.Where(t => parts.All(p => p.Tool != t.Tool)).ToList()) Taken.Remove(other);
        PartBox.ItemsSource = parts;
        PartBox.SelectedIndex = 0;
        Fit();
    }

    private void Typed(object sender, TextChangedEventArgs e) => Fit();
    private void Fit()
    {
        NothingText.Visibility = Taken.Count < 2 ? Visibility.Visible : Visibility.Collapsed;
        ToBox.IsEnabled = PartBox.IsEnabled = List.IsEnabled = !busy;
        TakeButton.IsEnabled = !busy && PartBox.SelectedItem is not null && Taken.Count < ToolShelf.MostParts;
        Accept.IsEnabled = !busy && isWhole && Taken.Count > 1 && NameBox.Text.Trim().Length > 0 && WhatBox.Text.Trim().Length > 0;
    }

    private async Task ShowAsync()
    {
        var its = ++reading;
        isWhole = false;
        Fit();
        var (text, left, problem) = Taken.Count == 0 ? ("", [], "") : await model.Main.CombinedAsync([.. Taken.Select(t => t.Tool)]);
        if (its != reading) return;
        isWhole = problem.Length == 0;
        (Preview.Text, Status.Text) = (HiddenNames.Own(text), problem);
        LeftOutText.Text = left.Count == 0 ? "" : Phrase.Of($"Not taken over from the top of these commands: {string.Join(Phrase.Comma, left)}. Add to the new one what it needs.");
        Fit();
    }

    private void TakeClick(object sender, RoutedEventArgs e) => Take();
    internal void Take() { if (PartBox.SelectedItem is PromptPart its && Taken.Count < ToolShelf.MostParts) Taken.Add(its.Again()); }
    private static PromptPart Of(object sender) => (PromptPart)((FrameworkElement)sender).DataContext;
    private void RemoveClick(object sender, RoutedEventArgs e) { Taken.Remove(Of(sender)); PartBox.Focus(); }
    private void UpClick(object sender, RoutedEventArgs e) => Move(Of(sender), -1);
    private void DownClick(object sender, RoutedEventArgs e) => Move(Of(sender), 1);
    internal void Move(PromptPart its, int by) { var at = Taken.IndexOf(its); if (at >= 0 && at + by >= 0 && at + by < Taken.Count) Taken.Move(at, at + by); }

    private async void AddClick(object sender, RoutedEventArgs e) => await AddAsync();
    internal async Task AddAsync()
    {
        if (busy || !Accept.IsEnabled || ToBox.SelectedItem is not AccountRow to) return;
        busy = true;
        Fit();
        var (answer, worked) = await model.CombineAsync(to, [.. Taken.Select(t => t.Tool)], NameBox.Text.Trim(), WhatBox.Text);
        busy = false;
        if (worked) { Taken.Clear(); await Shown; (NameBox.Text, WhatBox.Text) = ("", ""); }
        Status.Text = answer;
        Fit();
        MainWindow.Announce(Status);
        if (worked) CloseButton.Focus();
    }
}
