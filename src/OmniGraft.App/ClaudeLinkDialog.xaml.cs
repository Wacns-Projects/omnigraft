using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Asks which open Claude an answer from the browser is for. Nothing is chosen at first, as a guess could sign the wrong account in. It knows nothing of the link itself.</summary>
internal partial class ClaudeLinkDialog : Window
{
    private readonly MainModel model;
    private readonly IReadOnlyList<Account> waiting;

    public ClaudeLinkDialog(MainModel model, IReadOnlyList<Account> waiting)
    {
        (this.model, this.waiting) = (model, waiting);
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(480 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        ShowChoices();
        // The browser is in front. Windows lets the program that it has just started come before it.
        Loaded += (_, _) => { Activate(); if (HiddenPart.IsVisible) ShowButton.Focus(); else FocusFirst(); };
    }

    public Account? Chosen { get; private set; }

    /// A number in place of a name could be another account's in the open OmniGraft.
    private void ShowChoices()
    {
        var hides = HiddenNames.Hides;
        HiddenPart.Visibility = hides ? Visibility.Visible : Visibility.Collapsed;
        Choices.Visibility = hides ? Visibility.Collapsed : Visibility.Visible;
        Choices.ItemsSource = hides ? null : waiting.Append(Account.Default(Provider.Claude)).Select(a => new AccountRow(a, true)).ToList();
    }

    private void ShowNames(object sender, RoutedEventArgs e)
    {
        // Only here: the settings of this model are saved nowhere.
        model.HideNames = false;
        ShowChoices();
        UpdateLayout();
        FocusFirst();
    }

    private void FocusFirst() => AccountsPage.Parts(Choices).OfType<RadioButton>().FirstOrDefault()?.Focus();

    private void Choose(object sender, RoutedEventArgs e)
    {
        Chosen = ((AccountRow)((FrameworkElement)sender).DataContext).Account;
        PassButton.IsEnabled = true;
    }

    private void PassOn(object sender, RoutedEventArgs e) => DialogResult = Chosen is not null;
}
