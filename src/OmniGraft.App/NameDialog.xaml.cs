using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Asks for a name, and for a new account also which app it is for.</summary>
internal partial class NameDialog : Window
{
    private readonly Func<string, Task<string?>> save;

    private NameDialog(Window owner, string title, string accept, Func<string, Task<string?>>? save)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        Accept.Content = accept;
        this.save = save ?? (name => ((MainModel)owner.DataContext).AddAsync(Chosen.Provider, name));
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(420 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    public static NameDialog Add(Window owner, MainModel model)
    {
        var dialog = new NameDialog(owner, "Add account", "Add and open", null);
        foreach (var group in model.Groups)
            dialog.AppChoice.Items.Add(new ComboBoxItem { Content = group.Installed ? group.Label : $"{group.Label} (not installed)", Tag = group });
        dialog.AppChoice.SelectedIndex = 0;
        return dialog;
    }

    public static NameDialog Rename(Window owner, MainModel model, AccountRow row)
    {
        var dialog = new NameDialog(owner, $"Rename {row.FullName}", "Rename", name => model.RenameAsync(row, name));
        dialog.AppPart.Visibility = Visibility.Collapsed;
        dialog.NameBox.Text = row.Name;
        dialog.Hint.Text = row.CanOpen ? "Only the name changes. The account stays signed in." : "Only the name in OmniGraft changes, not the folder.";
        return dialog;
    }

    private AppGroup Chosen => (AppGroup)((ComboBoxItem)AppChoice.SelectedItem).Tag;

    private void AppChanged(object sender, SelectionChangedEventArgs e)
    {
        Accept.Content = Chosen.Installed ? "Add and open" : "Add";
        Hint.Text = Chosen.Installed
            ? $"{Chosen.Label} opens in a new window: sign in there once, and it stays signed in. {SignIn.Caution(Chosen.Provider)}".TrimEnd()
            : $"{Chosen.Missing} You can add the account now and open it once the app is installed.";
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = false;
        var problem = await save(NameBox.Text);
        Accept.IsEnabled = true;
        if (problem is null)
        {
            Close();
            return;
        }
        Problem.Text = problem;
        Problem.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(Problem).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        NameBox.Focus();
        NameBox.SelectAll();
    }
}
