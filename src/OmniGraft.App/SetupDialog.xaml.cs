using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Lets an account use the instructions, skills, extensions and settings of another one, and gives it its own back.</summary>
internal partial class SetupDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private readonly (CheckBox Box, SetupParts Part)[] boxes;
    private bool busy;

    public SetupDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        boxes = [(InstructionsBox, SetupParts.Instructions), (SkillsBox, SetupParts.Skills), (ExtensionsBox, SetupParts.Extensions), (SettingsBox, SetupParts.Settings)];
        foreach (var (box, part) in boxes) box.Visibility = SetupShare.PartsOf(row.Provider).HasFlag(part) ? Visibility.Visible : Visibility.Collapsed;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        FromBox.ItemsSource = model.SetupSources(row);
        FromBox.SelectedIndex = 0;
        NamesChanged();
        model.NamesChanged += NamesChanged;
        Closed += (_, _) => model.NamesChanged -= NamesChanged;
        Loaded += async (_, _) => await LoadAsync();
        Refresh();
    }

    private void NamesChanged()
    {
        Title = Phrase.Of($"Setup of {row.FullName}");
        Intro.Text = Phrase.Of($"{row.FullName} can use the setup of another account. What it has now is kept, and comes back when you stop this.");
        FromBox.Items.Refresh();
    }

    internal async Task LoadAsync()
    {
        (Account? From, SetupParts Parts)? its = null;
        try { its = await model.SetupOfAsync(row); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(Problem.Describe(e, Phrase.Of("The setup couldn’t be read."))); }
        OwnButton.Visibility = its is null ? Visibility.Collapsed : Visibility.Visible;
        if (its is { } now)
        {
            if (now.From is null) Say(Phrase.Of("The account it used isn’t in the list any more. It keeps what it got until you give it its own setup back."));
            FromBox.SelectedItem = model.SetupSources(row).FirstOrDefault(r => r.Account == now.From) ?? FromBox.SelectedItem;
            foreach (var (box, part) in boxes) box.IsChecked = now.Parts.HasFlag(part);
        }
        Refresh();
    }

    private SetupParts Chosen => boxes.Where(b => b.Box.IsChecked == true).Aggregate(SetupParts.None, (all, b) => all | b.Part);
    private void Changed(object sender, RoutedEventArgs e) => Refresh();
    private void Refresh() { if (OwnButton is not null && boxes is not null) (Accept.IsEnabled, OwnButton.IsEnabled) = (!busy && FromBox.SelectedItem is not null && Chosen != SetupParts.None, !busy); }

    private async void SaveClick(object sender, RoutedEventArgs e) => await UseAsync(FromBox.SelectedItem as AccountRow, Chosen);
    private async void OwnClick(object sender, RoutedEventArgs e) => await UseAsync(null, SetupParts.None);

    internal async Task UseAsync(AccountRow? from, SetupParts parts)
    {
        if (busy) return;
        busy = true;
        Refresh();
        var answer = await model.UseSetupAsync(row, from, parts);
        busy = false;
        await LoadAsync();
        Say(answer);
        if (from is null) FromBox.Focus(); else Accept.Focus();
    }

    private void Say(string text) { Status.Text = text; MainWindow.Announce(Status); }
}
