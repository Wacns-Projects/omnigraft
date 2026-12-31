using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How a project folder stands in the list: its name, group and colour.</summary>
internal partial class ProjectDetailsDialog : Window
{
    private readonly ProjectsModel model;
    private readonly ProjectRow row;

    public ProjectDetailsDialog(Window? owner, ProjectsModel model, ProjectRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(460 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        var note = row.Project.Note;
        FolderText.Text = row.Project.Folder;
        NameBox.Text = note.Name.Length > 0 ? note.Name : row.Name;
        GroupBox.ItemsSource = model.Groups;
        GroupBox.Text = note.Group;
        ColourChoice.SelectedValuePath = nameof(Choice<string>.Key);
        ColourChoice.ItemsSource = AccountMark.Colours.Prepend(new("", Phrase.Of("None", "a colour"))).ToList();
        ColourChoice.SelectedValue = AccountMarks.Colour(note.Colour) ?? "";
        PinBox.IsChecked = note.Pinned;
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();
    internal async Task SaveAsync()
    {
        if (!Accept.IsEnabled) return;
        Accept.IsEnabled = false;
        // Its own name is no choice, so that it follows the folder.
        var name = NameBox.Text.Trim() == ChatsModel.NameOf(row.Project.Folder) ? "" : NameBox.Text;
        var problem = await model.SaveAsync(row, name, GroupBox.Text, AccountMarks.Colour(ColourChoice.SelectedValue as string), PinBox.IsChecked == true);
        Accept.IsEnabled = true;
        if (problem is null) { Close(); return; }
        Status.Text = problem;
        MainWindow.Announce(Status);
    }
}
