using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows the prepared text about a tool that is missing or doesn’t work, and opens the assistant of an account with it once the person wants that.</summary>
internal partial class AskAssistantDialog : Window
{
    private readonly MainModel model;
    private readonly string here;
    private readonly string? onServer;
    private bool isBusy, isOpened;
    /// Ended once the accounts are listed.
    internal Task Shown { get; private set; } = Task.CompletedTask;

    /// <param name="onServer">The text for the same on a server, where that can be.</param>
    public AskAssistantDialog(Window? owner, MainModel model, string prompt, string? onServer = null)
    {
        (this.model, here, this.onServer) = (model, prompt, onServer);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 560);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        PromptBox.Text = prompt;
        ServerBox.Visibility = onServer is null ? Visibility.Collapsed : Visibility.Visible;
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (isBusy || !isOpened && PromptBox.Text != Prepared);
        Loaded += (_, _) => AccountBox.Focus();
        Refresh();
        Shown = ListAsync();
    }

    private string Prepared => ServerBox.IsChecked == true ? onServer! : here;

    private async Task ListAsync()
    {
        var (rows, why) = await model.RowsThatHelpAsync();
        AccountBox.ItemsSource = rows;
        // Which company gets the text is for the person to say.
        if (rows.Count == 1) AccountBox.SelectedIndex = 0;
        NobodyText.Text = why;
        Refresh();
    }

    private void Refresh()
    {
        Accept.IsEnabled = !isBusy && !isOpened && AccountBox.SelectedItem is AccountRow && PromptBox.Text.Trim().Length > 0;
        AccountBox.IsEnabled = ServerBox.IsEnabled = !isBusy && AccountBox.Items.Count > 0;
        PromptBox.IsReadOnly = isBusy;
    }

    /// Another account or text is another question.
    private void Anew() { isOpened = false; Status.Text = ""; Refresh(); }
    private void Chosen(object sender, SelectionChangedEventArgs e) => Anew();
    private void Typed(object sender, TextChangedEventArgs e) { if (Accept is not null) Anew(); }

    /// What the person wrote is kept, and only the sentence about the server comes or goes.
    private void ServerChanged(object sender, RoutedEventArgs e)
    {
        var isOn = ServerBox.IsChecked == true;
        var note = "\n\n" + ToolHelp.ServerNote;
        var text = OtherAssistants.Plain(PromptBox.Text);
        PromptBox.Text = text == OtherAssistants.Plain(isOn ? here : onServer!) ? isOn ? onServer! : here
            : !isOn ? text.Replace(note, "") : text.Contains(ToolHelp.ServerNote) ? text : text.TrimEnd() + note;
    }

    private async void OpenClick(object sender, RoutedEventArgs e) => await OpenAsync();
    internal async Task OpenAsync()
    {
        if (!Accept.IsEnabled || AccountBox.SelectedItem is not AccountRow row) return;
        isBusy = true;
        Refresh();
        var problem = await model.AskAssistantAsync(row, PromptBox.Text);
        (isBusy, isOpened) = (false, problem is null);
        Refresh();
        Status.Text = problem ?? Phrase.Of("Opened a terminal. Answer the questions of the assistant there, and look here again when it is done.");
        MainWindow.Announce(Status);
        // The button is off now, which would leave the keyboard nowhere.
        if (isOpened) CloseButton.Focus(); else Accept.Focus();
    }
}
