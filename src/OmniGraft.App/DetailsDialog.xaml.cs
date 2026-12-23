using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The group, the note and how the usage of one account is checked.</summary>
internal partial class DetailsDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;

    public DetailsDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Owner = owner;
        Title = "Details of " + row.FullName;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(420 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        GroupBox.ItemsSource = model.GroupNames;
        GroupBox.Text = row.Group;
        NoteBox.Text = row.Note;
        ChecksUsage.IsChecked = !row.Account.Paused;
        Source.Visibility = row.Account is { Provider: Provider.Claude, LimitsOnly: false } ? Visibility.Visible : Visibility.Collapsed;
        SourceChoice.SelectedValue = LimitSource.Known(row.Account.ReadFrom) ?? "";
        Loaded += (_, _) => GroupBox.Focus();
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = false;
        var problem = await model.DescribeAsync(row, GroupBox.Text, NoteBox.Text, ChecksUsage.IsChecked != true, LimitSource.Known((string)SourceChoice.SelectedValue));
        Accept.IsEnabled = true;
        if (problem is null) { Close(); return; }
        Problem.Text = problem;
        Problem.Visibility = Visibility.Visible;
    }
}
