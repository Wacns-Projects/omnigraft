using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>Tokens and their estimated price, from the records on this PC.</summary>
internal partial class TokensWindow : Window
{
    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(TokensWindow));

    private readonly TokensModel model;

    public TokensWindow(TokensModel model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        // Narrower than this, the figures would be cut off.
        MinWidth = Math.Min(Math.Max(460, 290 * TextSize.Scale), SystemParameters.WorkArea.Width);
        Width = Math.Min(720 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(760 * TextSize.Scale, SystemParameters.WorkArea.Height);
        foreach (var box in new[] { FirstDay, LastDay })
        {
            box.DateValidationError += (_, e) => model.RefuseDate(e.Text);
            // The box says nothing when the day it already has is typed. After a refusal it puts that day back itself.
            box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, e) =>
            {
                if (e.OriginalSource is DatePickerTextBox inside && inside.Text != box.SelectedDate?.ToString("d", Wording.Dates)) model.ForgetRefused();
            }));
            // The calendar takes the scale from here, but its popup cuts off what has no room above or below the box.
            box.CalendarOpened += (_, _) =>
            {
                if (box.Template.FindName("PART_Popup", box) is not Popup { Child: FrameworkElement calendar }) return;
                var room = calendar.DesiredSize.Height;
                calendar.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
                var part = Math.Min(1, room / calendar.DesiredSize.Height);
                calendar.LayoutTransform = new ScaleTransform(part, part);
            };
            // There may be more room the next time.
            box.CalendarClosed += (_, _) => { if (box.Template.FindName("PART_Popup", box) is Popup { Child: FrameworkElement calendar }) calendar.LayoutTransform = Transform.Identity; };
            // The Escape that puts the calendar away would close the window as well.
            var open = false;
            box.PreviewKeyDown += (_, _) => open = box.IsDropDownOpen;
            box.KeyDown += (_, e) => e.Handled |= open && e.Key == Key.Escape;
            // The keyboard is on the box inside, so that needs the name for a screen reader.
            box.Loaded += (_, _) => { if (box.Template.FindName("PART_TextBox", box) is DatePickerTextBox inside) AutomationProperties.SetName(inside, AutomationProperties.GetName(box)); };
        }
        Loaded += async (_, _) => await model.CountAsync();
        Activated += async (_, _) => await model.LookAgainAsync();
        SizeChanged += (_, _) => IsNarrow = ActualWidth / TextSize.Scale < 520;
        model.PropertyChanged += (_, e) =>
        {
            // A box that was emptied keeps its day, but would go on showing nothing.
            if (e.PropertyName is nameof(TokensModel.OwnFrom) or nameof(TokensModel.OwnTo)) Dispatcher.BeginInvoke(() =>
            {
                foreach (var box in new[] { FirstDay, LastDay }) if (box.Text.Length == 0 && box.SelectedDate is { } day) box.Text = day.ToString("d", Wording.Dates);
            });
        };
        // Windows tells a screen reader only when asked to.
        model.PropertyChanged += (_, e) =>
        {
            var text = e.PropertyName switch
            {
                nameof(TokensModel.Problem) when model.Problem.Length > 0 => ProblemText,
                nameof(TokensModel.DateProblem) when model.DateProblem.Length > 0 => DateText,
                _ => null,
            };
            if (text is not null)
                (UIElementAutomationPeer.FromElement(text) ?? UIElementAutomationPeer.CreatePeerForElement(text)).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        };
        Closed += (_, _) => model.Close();
    }

    /// The figures of a line go under its name when there isn't room beside it.
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    private async void Count(object sender, RoutedEventArgs e) => await model.CountAsync();
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private async void CountAgain(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Forget the counts and make them again from the chats still on this PC?\n\n"
            + "Claude Code deletes old chats after a while. Chats that are gone can’t be counted again, so older totals may drop.",
            "Start over", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK) await model.CountAsync(again: true);
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"omnigraft-tokens-{DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}.csv", Filter = "Spreadsheet file (*.csv)|*.csv", DefaultExt = ".csv" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var text = await model.ExportAsync();
            // Excel reads letters outside English only with the mark at the start.
            await System.IO.File.WriteAllTextAsync(dialog.FileName, text, new UTF8Encoding(true));
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Problem.Describe(problem, "The file couldn’t be saved."), "OmniGraft", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
