using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>The group, the note and the usage checks of one account.</summary>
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
        GroupBox.ItemsSource = model.GroupNames;
        GroupBox.Text = row.Group;
        NoteBox.Text = row.Note;
        ChecksUsage.IsChecked = !row.Account.Paused;
        Loaded += (_, _) => GroupBox.Focus();
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = false;
        var problem = await model.DescribeAsync(row, GroupBox.Text, NoteBox.Text, ChecksUsage.IsChecked != true);
        Accept.IsEnabled = true;
        if (problem is null) { Close(); return; }
        Problem.Text = problem;
        Problem.Visibility = Visibility.Visible;
    }
}
