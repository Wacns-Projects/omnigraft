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
        Languages.Dress(this);
        Owner = owner;
        Title = Phrase.Of($"Remove {row.RealFullName}");
        Question.Text = Phrase.Of($"Remove “{row.RealNameShown}” from OmniGraft?");
        if (row.Account.Imported)
        {
            Choices.Visibility = Visibility.Collapsed;
            Explanation.Visibility = Visibility.Visible;
            Explanation.Text = row.Account.LimitsOnly
                ? Phrase.Of("The folder and the sign-in in it belong to another tool and stay as they are. OmniGraft forgets the limits it has kept, and the token counts unless you also added the folder under Usage and cost.")
                : row.Account.IsPersonsFolder ? Phrase.Of("You made its folder yourself, so it stays as it is, with the sign-in and the conversations in it. OmniGraft forgets the limits and token counts it has kept.")
                : Phrase.Of("Its files belong to Claude Graft, so they stay where they are and it keeps working there.");
        }
        if (model.HasWebSignIn(row))
        {
            KeepText.Text = Phrase.Of(row.Account.Imported ? "Keep what OmniGraft made for it, including the live web sign-in in its own browser"
                : "Keep its files, including the sign-in and the live web sign-in in its own browser");
            DeleteText.Text = Phrase.Of(row.Account.Imported
                ? "Delete what OmniGraft made for it for good, including Claude Code’s sign-in, the web sign-in in its own browser, local history and kept copies of conversations. Those under Deleted go to the Recycle Bin"
                : "Delete its files for good, including the sign-in, the web sign-in in its own browser, local history and kept copies of conversations. Those under Deleted go to the Recycle Bin");
            // Or nothing in the window could delete that sign-in.
            Choices.Visibility = Visibility.Visible;
        }
        if (row.IsOpen == true)
        {
            Choices.Visibility = Visibility.Collapsed;
            Fail(row.IsHidden
                ? Phrase.Of($"“{row.RealNameShown}” is still running without a window. Choose Quit in its menu first, then remove it.")
                : Phrase.Of($"“{row.RealNameShown}” is open. Close it first, then remove it."));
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
        if (Accept is not null) Accept.Content = Delete.IsChecked == true ? Phrase.Of("Remove and delete files") : Phrase.Of("Remove", "a button");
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
