using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How fast the models were, where the cost went, and what could make it less.</summary>
internal partial class SavingsDialog : Window
{
    private readonly TokensModel model;
    private readonly Action<Window, Account> settings;
    private SpentView? shown;

    public SavingsDialog(Window? owner, TokensModel model, Action<Window, Account> settings)
    {
        (this.model, this.settings) = (model, settings);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(640 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        AboutText.Text = Phrase.Of("Adding up…");
        Loaded += async (_, _) => await ShowAsync();
    }

    internal async Task ShowAsync()
    {
        try { shown = await model.SpentAsync(); }
        catch (Exception e) { AboutText.Text = Problem.Describe(e, Phrase.Of("This couldn’t be added up.")); return; }
        AboutText.Text = shown.About;
        (TipList.ItemsSource, ModelList.ItemsSource) = (shown.Tips, shown.Models);
        NoTips.Visibility = shown.Tips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Found.Visibility = shown.Models.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PartChoice.SelectedIndex = 0;
    }

    private void PartChosen(object sender, SelectionChangedEventArgs e)
    {
        if (shown is null || PartChoice.SelectedValue is not TokenPart part) return;
        PartList.ItemsSource = shown.Parts[part];
        PartNote.Text = part switch
        {
            TokenPart.Helper => Phrase.Of("Helpers are the agents that a conversation starts for a part of its work."),
            TokenPart.Branch => Phrase.Of("The Git branch the project was on at each reply. Only Claude Code and Codex record it, and Codex only once for a conversation."),
            TokenPart.Pull => Phrase.Of("Only Claude Code records a pull request. What a conversation used before it, since the one before, counts for it, and what came after the last one too."),
            _ => Phrase.Of("A reply that used several tools is shared equally between them. The tools of a connected server are one line. Only Claude Code and Codex record them."),
        };
    }

    private void OpenSettings(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { DataContext: TipLine tip }) settings(this, tip.Most); }
}
