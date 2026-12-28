using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class RemoveDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;

    /// With the real name, so that nobody deletes another account than they mean. Whoever opens it asks first while names are hidden.
    public RemoveDialog(Window? owner, MainModel model, AccountRow row)
    {
        this.model = model;
        this.row = row;
        InitializeComponent();
        Owner = owner;
        Title = $"Remove {row.RealFullName}";
        Question.Text = $"Remove “{row.RealName}” from OmniGraft?";
        if (row.Account.Imported)
        {
            Choices.Visibility = Visibility.Collapsed;
            Explanation.Visibility = Visibility.Visible;
            Explanation.Text = row.Account.LimitsOnly
                ? "The folder and the sign-in in it belong to another tool and stay as they are. OmniGraft forgets the limits it has kept, and the token counts unless you also added the folder under Usage and cost."
                : row.Account.IsPersonsFolder ? Phrase.Of("You made its folder yourself, so it stays as it is, with the sign-in and the conversations in it. OmniGraft forgets the limits and token counts it has kept.")
                : "Its files belong to Claude Graft, so they stay where they are and it keeps working there.";
        }
        if (model.HasWebSignIn(row))
        {
            var what = row.Account.Imported ? "what OmniGraft made for it" : "its files";
            KeepText.Text = $"Keep {what}, including {(row.Account.Imported ? "" : "the sign-in and ")}the live web sign-in in its own browser";
            DeleteText.Text = $"Delete {what} for good, including {(row.Account.Imported ? "Claude Code’s sign-in" : "the sign-in")}, the web sign-in in its own browser, local history and kept copies of conversations. Those under Deleted go to the Recycle Bin";
            // Or nothing in the window could delete that sign-in.
            Choices.Visibility = Visibility.Visible;
        }
        if (row.IsOpen == true)
        {
            Choices.Visibility = Visibility.Collapsed;
            Fail(row.IsHidden
                ? $"“{row.RealName}” is still running without a window. Choose Quit in its menu first, then remove it."
                : $"“{row.RealName}” is open. Close it first, then remove it.");
        }
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(420 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => Cancel.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    private void ChoiceChanged(object sender, RoutedEventArgs e)
    {
        // Also raised while the window is still being built.
        if (Accept is not null) Accept.Content = Delete.IsChecked == true ? "Remove and delete files" : "Remove";
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = false;
        if (await model.RemoveAsync(row, Delete.IsChecked == true) is not { } problem) Close();
        // The window can be gone by now, as hiding the names closes it.
        else if (IsVisible) Fail(problem);
        else model.Say(problem, true);
    }

    private void Fail(string problem)
    {
        Accept.IsEnabled = row.IsOpen != true;
        Problem.Text = problem;
        Problem.Visibility = Visibility.Visible;
        MainWindow.Announce(Problem);
    }
}
