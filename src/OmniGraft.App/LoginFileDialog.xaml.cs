using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows the file with a ChatGPT login after a warning, and saves what the person changed in it. What was there before can be put back until the window is closed.</summary>
internal partial class LoginFileDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private string saved = "";
    private string? before;
    private bool busy;

    public LoginFileDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        AccountName.Text = row.FullName;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 560);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        Loaded += (_, _) => ShowButton.Focus();
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= busy || Covered.IsHiding(this) && FileBox.Text != saved;
    }

    private async void ShowClick(object sender, RoutedEventArgs e) => await ShowAsync();
    internal async Task ShowAsync()
    {
        try { saved = await model.ReadLoginFileAsync(row); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(Problem.Describe(e, Phrase.Of("The login file couldn’t be read."))); return; }
        (FileBox.Text, FileBox.Visibility, ShowButton.Visibility) = (saved, Visibility.Visible, Visibility.Collapsed);
        Accept.IsEnabled = false;
        Say("");
        FileBox.Focus();
    }

    private void Typed(object sender, RoutedEventArgs e) => Accept.IsEnabled = !busy && FileBox.Text != saved;

    private async void Save(object sender, RoutedEventArgs e) => await SaveAsync(FileBox.Text, isBack: false);
    private async void PutBack(object sender, RoutedEventArgs e) { if (before is { } its) await SaveAsync(its, isBack: true); }

    internal async Task SaveAsync(string text, bool isBack)
    {
        if (busy) return;
        if (!isBack && LoginFile.Problem(text) is { } wrong) { Say(wrong); FileBox.Focus(); return; }
        (busy, Accept.IsEnabled) = (true, false);
        var problem = await model.SaveLoginFileAsync(row, text, saved, isBack);
        busy = false;
        if (problem is not null) { Accept.IsEnabled = FileBox.Text != saved; Say(problem); return; }
        before = isBack ? null : before ?? saved;
        (saved, FileBox.Text) = (text, text);
        Accept.IsEnabled = false;
        BackButton.Visibility = before is null ? Visibility.Collapsed : Visibility.Visible;
        Say(isBack ? Phrase.Of("What was there is back.") : Phrase.Of("Saved. Until you close this window, you can put back what was there."));
        CloseButton.Focus();
    }

    private void Say(string text)
    {
        Status.Text = text;
        if (text.Length > 0) MainWindow.Announce(Status);
    }
}
