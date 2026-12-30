using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OmniGraft.App;

/// <summary>Offers to ask which Claude a browser sign-in is for, below the accounts, once there is more than one Claude. Its DataContext is the model of the app.</summary>
internal partial class LinkOfferBox : UserControl
{
    public LinkOfferBox()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    private MainModel Model => (MainModel)DataContext;

    /// The person comes back from Windows, where nobody tells what was chosen.
    public void Look()
    {
        var wasDone = Model.LinksAreDone;
        Model.LookAgainAtClaudeLinks();
        UpdateLayout();
        if (!wasDone && Model.LinksAreDone && CardText.IsVisible) MainWindow.Announce(CardText);
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        var hadKeyboard = IsKeyboardFocusWithin;
        Model.AcceptLinks();
        UpdateLayout();
        // The button that was pressed is gone.
        if (hadKeyboard) (AgainButton.IsVisible ? AgainButton : CloseButton.IsVisible ? CloseButton : SetUpButton).Focus();
        MainWindow.Announce(AnswerText.IsVisible ? AnswerText : CardText);
    }

    private async void Ask(object sender, RoutedEventArgs e) { await Model.AskForClaudeLinksAsync(); SayAnswer(); }
    private async void ShowApps(object sender, RoutedEventArgs e) { await Model.ShowDefaultAppsAsync(); SayAnswer(); }
    private void SayAnswer() { UpdateLayout(); if (AnswerText.IsVisible) MainWindow.Announce(AnswerText); }

    private void Refuse(object sender, RoutedEventArgs e)
    {
        // The whole card goes, and the keyboard would be nowhere.
        for (var i = 0; i < 4 && IsKeyboardFocusWithin && Keyboard.FocusedElement is UIElement at; i++) at.MoveFocus(new(FocusNavigationDirection.Previous));
        Model.RefuseLinks();
    }
}
