using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OmniGraft.App;

/// <summary>Offers to start OmniGraft with Windows, below a feature that needs it to run. Put it in SettingLine.Below, with a StartOffer.</summary>
internal partial class StartOfferBox : UserControl
{
    public StartOfferBox()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    private void Accept(object sender, RoutedEventArgs e) => Answer(its => its.Accept());
    private void Refuse(object sender, RoutedEventArgs e) => Answer(its => its.Refuse());

    private void Answer(Action<StartOffer> answer)
    {
        // The buttons go, and the keyboard would be nowhere.
        if (IsKeyboardFocusWithin) StartButton.MoveFocus(new(FocusNavigationDirection.Previous));
        answer((StartOffer)DataContext);
        UpdateLayout();
        MainWindow.Announce(AnswerText);
    }
}
