using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Makes a picture of the tokens of a period, to save or to copy.</summary>
internal partial class SharePictureDialog : Window
{
    private readonly TokensModel model;
    private readonly Action<BitmapSource> copy;
    private Recap? recap;
    private int asked;

    public SharePictureDialog(TokensModel model, Action<BitmapSource>? copy = null)
    {
        (this.model, this.copy) = (model, copy ?? Clipboard.SetImage);
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(690 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        var periods = model.RecapPeriods();
        PeriodBox.ItemsSource = periods;
        // With nothing on screen, a year still has something to show.
        PeriodBox.SelectedIndex = model.HasUse || periods.Count == 1 ? 0 : 1;
    }

    private RecapPeriod Period => (RecapPeriod)PeriodBox.SelectedItem;
    internal string FileName => $"omnigraft-{Period.Last.ToString(Period.IsYear ? "yyyy" : "yyyy-MM-dd", CultureInfo.InvariantCulture)}.png";

    private async void ChoosePeriod(object sender, SelectionChangedEventArgs e)
    {
        var turn = ++asked;
        // The picture on screen is still that of the other period.
        SaveButton.IsEnabled = CopyButton.IsEnabled = false;
        StatusText.Text = "";
        var made = await model.RecapAsync(Period);
        if (turn != asked) return;
        recap = made;
        (EmptyText.Visibility, Preview.Visibility) = made is null ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        EmptyText.Text = made is null ? model.EmptyText : "";
        if (made is null) MainWindow.Announce(EmptyText);
        SaveButton.IsEnabled = CopyButton.IsEnabled = made is not null;
        ShowCard();
    }

    private void Choose(object sender, RoutedEventArgs e) => ShowCard();

    private void ShowCard()
    {
        // What was saved or copied is no longer what is shown.
        StatusText.Text = "";
        if (recap is null) return;
        var card = recap.Card(PriceBox.IsChecked == true, ModelsBox.IsChecked == true, BadgesBox.IsChecked == true);
        Card.DataContext = card;
        Words.Text = card.Text;
        AutomationProperties.SetName(Card, card.Text);
    }

    private BitmapSource Render() => Picture.Render(Card, new(Card.ActualWidth, Card.ActualHeight), 1);

    private void Say(string text)
    {
        StatusText.Text = text;
        MainWindow.Announce(StatusText);
    }

    private void ChooseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = FileName, Filter = Phrase.Of("Picture (*.png)") + "|*.png", DefaultExt = ".png" };
        if (dialog.ShowDialog(this) == true) Save(dialog.FileName);
    }

    internal void Save(string path)
    {
        try
        {
            Picture.Save(Render(), path);
            Say(Phrase.Of("Saved."));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { Say(Problem.Describe(problem, Phrase.Of("The picture couldn’t be saved."))); }
    }

    private void Copy(object sender, RoutedEventArgs e)
    {
        try
        {
            copy(Render());
            Say(Phrase.Of("Copied."));
        }
        catch (ExternalException) { Say(Phrase.Of("The picture couldn’t be copied, because another program is using the clipboard. Try again.")); }
    }
}
