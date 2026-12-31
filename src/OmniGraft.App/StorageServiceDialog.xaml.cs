using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Address and sign-in of a storage service that speaks WebDAV or S3. It is asked before anything is saved.</summary>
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
        KindBox.SelectedIndex = 0;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 500);
        MaxHeight = SystemParameters.WorkArea.Height;
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && AddressBox.Text.Length + PasswordBox.Password.Length > 0;
        Loaded += (_, _) => AddressBox.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    internal bool IsS3 => KindBox.SelectedIndex == 1;

    private void ShowKind(object sender, RoutedEventArgs e)
    {
        Status.Text = "";
        RegionLine.Visibility = IsS3 ? Visibility.Visible : Visibility.Collapsed;
        UserLine.Text = IsS3 ? Phrase.Of("Access _key ID") : Phrase.Of("Na_me");
        PasswordLine.Text = IsS3 ? Phrase.Of("_Secret access key") : Phrase.Of("Pass_word");
        AddressLine.Note = IsS3 ? Phrase.Of("The server, the bucket and a folder, such as https://s3.eu-central-1.amazonaws.com/my-bucket/OmniGraft") : Phrase.Of("Such as https://cloud.example.com/remote.php/dav/files/me/OmniGraft");
        PasswordLine.Note = IsS3 ? Phrase.Of("Best use a key that may only read, write, delete and list in this bucket") : Phrase.Of("Best an app password, which you can take back at the service");
        Card.Note = IsS3
            ? Phrase.Of("Amazon S3, Cloudflare R2, Backblaze B2, MinIO and many others. OmniGraft sends only its small files there. The secret is encrypted for your Windows account and never sent: each request is signed with it.")
            : Phrase.Of("Nextcloud, ownCloud and many others have such an address in their settings. OmniGraft sends only its small files there. The password is encrypted for your Windows account and goes only to this address.");
    }

    private async void Connect(object sender, RoutedEventArgs e) => await ConnectAsync();

    internal async Task ConnectAsync()
    {
        if (busy) return;
        if (WebFolder.Look(AddressBox.Text, IsS3).Problem is { } wrong) { Say(wrong); AddressBox.Focus(); return; }
        (busy, Accept.IsEnabled) = (true, false);
        Say(Phrase.Of("Asking the storage service…"));
        var (folder, problem) = await model.ConnectAsync(AddressBox.Text, UserBox.Text.Trim(), IsS3 ? PasswordBox.Password.Trim() : PasswordBox.Password, IsS3 ? RegionBox.Text : null);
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
