using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Address and sign-in of a storage service that speaks WebDAV. It is asked before anything is saved.</summary>
internal partial class StorageServiceDialog : Window
{
    private readonly SyncModel model;
    private bool busy;
    /// The folder here that stands for the one there, once it answered.
    public string Folder { get; private set; } = "";

    public StorageServiceDialog(SyncModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 500);
        MaxHeight = SystemParameters.WorkArea.Height;
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && AddressBox.Text.Length + PasswordBox.Password.Length > 0;
        Loaded += (_, _) => AddressBox.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    private async void Connect(object sender, RoutedEventArgs e) => await ConnectAsync();

    internal async Task ConnectAsync()
    {
        if (busy) return;
        if (WebFolder.Look(AddressBox.Text).Problem is { } wrong) { Say(wrong); AddressBox.Focus(); return; }
        (busy, Accept.IsEnabled) = (true, false);
        Say(Phrase.Of("Asking the storage service…"));
        var (folder, problem) = await model.ConnectAsync(AddressBox.Text, UserBox.Text.Trim(), PasswordBox.Password);
        (busy, Accept.IsEnabled) = (false, true);
        if (problem.Length > 0) { Say(problem); return; }
        Folder = folder;
        Close();
    }

    private void Say(string text)
    {
        Status.Text = text;
        MainWindow.Announce(Status);
    }
}
