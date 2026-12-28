using System.Windows;
using System.Windows.Automation;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Stands in the main window for a page that is in a window of its own, and leads to it or brings it back.</summary>
internal partial class OutPage : AppPage
{
    private readonly Action<Place> go, back;
    private Place place;

    public OutPage(Action<Place> go, Action<Place> back)
    {
        (this.go, this.back) = (go, back);
        InitializeComponent();
        Languages.Dress(this);
    }

    public void StandFor(Place page)
    {
        place = page;
        var label = MenuPages.Label(page);
        Heading.Text = label;
        Where.Text = Phrase.Of($"{label} is open in its own window.");
        AutomationProperties.SetName(this, Where.Text);
        // Both say “its” and “it”, which nobody hears who comes to them by Tab.
        AutomationProperties.SetHelpText(GoButton, Where.Text);
        AutomationProperties.SetHelpText(BackButton, Where.Text);
    }

    public override void TakeKeyboard() => GiveKeyboard(GoButton);

    private void GoThere(object sender, RoutedEventArgs e) => go(place);
    private void BringBack(object sender, RoutedEventArgs e) => back(place);
}
