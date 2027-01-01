using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows what a newer version of a skill changes, and takes it only then.</summary>
internal partial class SkillUpdateDialog : Window
{
    private readonly ToolsModel model;
    private readonly ToolPlace place;
    private readonly SkillUpdate update;
    private bool busy;

    public SkillUpdateDialog(Window? owner, ToolsModel model, ToolPlace place, SkillUpdate update)
    {
        (this.model, this.place, this.update) = (model, place, update);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        AboutText.Text = Phrase.Of($"{update.Next.Label} on GitHub has a newer version of “{HiddenNames.Own(place.Tool.Name)}” for {place.Name}. Nothing has changed here yet.");
        ChangesList.ItemsSource = update.Changes.Select(c => new ListLine<SkillChange>(c, HiddenNames.Own(c.Name), c.MayRun ? Word(c.Kind) + " · " + Phrase.Of("can run as a program") : Word(c.Kind))).ToList();
        ChangesList.SelectedIndex = 0;
        Caution.Text = Phrase.Of("A skill tells the assistant what to do with your rights on this PC. Read what is new, and take it only if you trust it.");
        Caution.Visibility = Visibility.Visible;
    }

    private static string Word(SkillChangeKind kind) => kind switch
    {
        SkillChangeKind.New => Phrase.Of("New file"), SkillChangeKind.Changed => Phrase.Of("Changed"), SkillChangeKind.Gone => Phrase.Of("Goes"), _ => Phrase.Of("You changed this one, so yours stays"),
    };

    private void ChangeChosen(object sender, SelectionChangedEventArgs e)
    {
        if (ChangesList.SelectedItem is not ListLine<SkillChange> its) return;
        ChangeText.Text = its.Its.Lines is { } lines ? HiddenNames.Own(SkillFinderDialog.Beginning(lines)) : Phrase.Of("This file isn’t a text, so it can’t be shown here.");
        ChangeText.ScrollToHome();
    }

    private async void UpdateClick(object sender, RoutedEventArgs e) => await UpdateAsync();
    internal async Task UpdateAsync()
    {
        if (busy) return;
        (busy, Accept.IsEnabled) = (true, false);
        var (answer, worked) = await model.UpdateSkillAsync(place, update);
        busy = false;
        Status.Text = answer;
        // After a change meanwhile the same would only fail again, but one that is open can be closed.
        Accept.IsEnabled = !worked;
        MainWindow.Announce(Status);
        if (worked) CloseButton.Focus();
    }
}
