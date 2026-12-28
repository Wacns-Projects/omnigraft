using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>As many equal columns as fit, each as wide as its widest item, so that they stand below each other at any size of text.</summary>
internal sealed class EvenPanel : Panel
{
    private Size cell;
    private int ColumnsIn(double width) => cell.Width <= 0 || double.IsInfinity(width) ? Math.Max(Children.Count, 1) : Math.Clamp((int)(width / cell.Width), 1, Math.Max(Children.Count, 1));

    protected override Size MeasureOverride(Size room)
    {
        cell = new();
        foreach (UIElement child in Children)
        {
            child.Measure(new(room.Width, double.PositiveInfinity));
            cell = new(Math.Max(cell.Width, child.DesiredSize.Width), Math.Max(cell.Height, child.DesiredSize.Height));
        }
        var columns = ColumnsIn(room.Width);
        return new(columns * cell.Width, (Children.Count + columns - 1) / columns * cell.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var columns = ColumnsIn(size.Width);
        for (var i = 0; i < Children.Count; i++) Children[i].Arrange(new(i % columns * cell.Width, i / columns * cell.Height, cell.Width, cell.Height));
        return size;
    }
}

/// <summary>The days on which the person works, for today's share of a limit.</summary>
internal partial class WorkDaysBox : UserControl
{
    private MainModel? model;

    public WorkDaysBox()
    {
        InitializeComponent();
        // Before the names of the days, which come from the language by themselves.
        Languages.Dress(this);
        var dates = CultureInfo.CurrentCulture.DateTimeFormat;
        for (var i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)(((int)dates.FirstDayOfWeek + i) % 7);
            var box = new CheckBox { Content = dates.GetDayName(day), Tag = day, MinWidth = 0, Margin = new(0, 0, 20, 0) };
            AutomationProperties.SetHelpText(box, Phrase.Of("A working day"));
            box.Click += (_, _) => { model?.SetWorksOn(day, box.IsChecked == true); Show(); };
            Days.Children.Add(box);
        }
        DataContextChanged += (_, _) => Follow(DataContext as MainModel);
        Loaded += (_, _) => Follow(DataContext as MainModel);
        Unloaded += (_, _) => Follow(null);
    }

    private void Follow(MainModel? next)
    {
        if (model is not null) model.PropertyChanged -= ModelChanged;
        model = next;
        if (model is not null) model.PropertyChanged += ModelChanged;
        Show();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e) { if (string.IsNullOrEmpty(e.PropertyName)) Show(); }

    private void Show()
    {
        if (model is null) return;
        var boxes = Days.Children.Cast<CheckBox>().ToList();
        foreach (var box in boxes) box.IsChecked = model.WorksOn((DayOfWeek)box.Tag);
        // The last one can't go.
        foreach (var box in boxes) box.IsEnabled = box.IsChecked != true || boxes.Count(b => b.IsChecked == true) > 1;
    }
}
