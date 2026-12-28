using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What is inside the category How to use OmniGraft of the settings: the setup guide, the demo and the pages of help.</summary>
internal partial class HowToBox : UserControl
{
    /// The button of a page was pressed.
    internal event Action<HowTo>? Leads;

    public HowToBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        SceneChoice.ItemsSource = DemoScenes.All;
        SceneChoice.SelectedIndex = 0;
        foreach (var group in HowTos.All.GroupBy(h => h.Group))
        {
            var card = new SettingCard { Heading = group.Key };
            foreach (var its in group) card.Items.Add(LineOf(its));
            Cards.Children.Add(card);
        }
        // Before an answer from earlier is read again.
        IsVisibleChanged += (_, _) => Look();
        DataContextChanged += (_, _) => Look();
    }

    private MainModel? Model => DataContext as MainModel;

    private void Look()
    {
        DemoText.Text = "";
        if (Model is not { } model) return;
        if (model.Scene is null) return;
        DemoLine.IsEnabled = false;
        DemoLine.Note = Phrase.Of("This is the demo. To see another situation, choose it in your own OmniGraft.");
        SceneNote.Visibility = Visibility.Collapsed;
    }

    private SettingLine LineOf(HowTo its)
    {
        var parts = new StackPanel { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 8, 0, 6), Visibility = Visibility.Collapsed };
        foreach (var (step, i) in its.Steps.Select((s, i) => (s, i)))
        {
            var row = new DockPanel { Margin = new(0, 0, 0, 8) };
            row.Children.Add(new TextBlock { Text = $"{i + 1}.", MinWidth = 24 });
            row.Children.Add(new TextBlock { Text = step, TextWrapping = TextWrapping.Wrap });
            parts.Children.Add(row);
        }
        if (its.Caution.Length > 0) parts.Children.Add(new CautionText { Text = its.Caution, Margin = new(0, 4, 0, 12) });
        var lead = new Button { Content = its.Button, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 4, 0, 0) };
        AutomationProperties.SetHelpText(lead, its.Title);
        lead.Click += (_, _) => Leads?.Invoke(its);
        parts.Children.Add(lead);

        var more = new Unfold { Style = (Style)FindResource("UnfoldButton") };
        more.Checked += (_, _) => parts.Visibility = Visibility.Visible;
        more.Unchecked += (_, _) => parts.Visibility = Visibility.Collapsed;
        var line = new SettingLine { Text = its.Title, Note = its.Note, Words = its.Words, Content = more, Below = parts };
        // A page that is off is nowhere, so nothing here leads to it. By a binding, as the search asks while this isn't on screen.
        if (its.Place is Place.Conversations or Place.Agents) line.SetBinding(VisibilityProperty, new Binding(nameof(MainModel.ShowConversations)) { Converter = new BooleanToVisibilityConverter() });
        return line;
    }

    private void ShowGuide(object sender, RoutedEventArgs e) => Model?.GoToGuide?.Invoke();

    private void SceneChanged(object sender, SelectionChangedEventArgs e)
    {
        SceneNote.Text = (SceneChoice.SelectedItem as DemoScene)?.Note ?? "";
        DemoText.Text = "";
    }

    private async void OpenDemo(object sender, RoutedEventArgs e) => await TryDemoAsync();

    internal async Task TryDemoAsync()
    {
        if (Model is not { } model || SceneChoice.SelectedItem is not DemoScene scene) return;
        DemoButton.IsEnabled = false;
        DemoText.Text = await model.OpenDemoAsync(scene);
        DemoButton.IsEnabled = true;
        MainWindow.Announce(DemoText);
    }
}
