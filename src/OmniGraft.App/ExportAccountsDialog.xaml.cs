using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An account that can be saved in the file.</summary>
internal sealed class ExportLine(AccountRow row) : Observable
{
    private bool chosen = true;
    public AccountRow Row => row;
    public string Name => row.FullName;
    public void NamesChanged() => Changed(nameof(Name));
    public bool Chosen { get => chosen; set => Set(ref chosen, value); }
}

/// <summary>Saves chosen accounts in a file, for another PC. It stays open when the names are hidden, as nobody else knows the password.</summary>
internal partial class ExportAccountsDialog : Window, IWritesNames
{
    private readonly MainModel model;
    private readonly List<ExportLine> lines;
    private bool busy;
    private Func<string> said = () => "";

    /// Replaced by tests, which can't answer a dialog.
    internal Func<string?> Choose { get; set; }
    internal Action<string> Copy { get; set; } = text => Clipboard.SetDataObject(Secret(text), copy: true);

    public ExportAccountsDialog(MainModel model)
    {
        this.model = model;
        lines = model.Exportable.Select(r => new ExportLine(r)).ToList();
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        List.ItemsSource = lines;
        PasswordBox.Text = AccountFile.NewPassword();
        Choose = () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = Phrase.Of("Export accounts"), Filter = ImportAccountsDialog.OwnFiles, DefaultExt = AccountFile.Ending,
                FileName = Phrase.Bare(Phrase.Of($"Accounts {DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}")) + AccountFile.Ending,
            };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        Refresh();
        model.NamesChanged += NamesChanged;
        Closed += (_, _) => model.NamesChanged -= NamesChanged;
    }

    private void NamesChanged()
    {
        foreach (var line in lines) line.NamesChanged();
        Status.Text = said();
    }

    private void ChoiceChanged(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        // Also raised while the window is still being built.
        if (Note is null) return;
        var withLogins = WithLogins.IsChecked == true;
        PasswordPart.Visibility = withLogins ? Visibility.Visible : Visibility.Collapsed;
        // What is being saved can't change any more, above all the password.
        List.IsEnabled = WithLogins.IsEnabled = PasswordPart.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy && lines.Any(l => l.Chosen);
        Note.Text = lines.Count == 0 ? Phrase.Of("There are no accounts to export yet. Those you add show up here.")
            : withLogins ? Phrase.Of("Logins of ChatGPT and of the commands claude, kimi and grok move to the other PC. Sign in there once to the Claude app and to Antigravity. Conversations aren’t in the file.")
            : Phrase.Of("The file has their names, tags and notes, which anyone who has it can read. On the other PC, sign in once to each. Conversations aren’t in it.");
    }

    private void CopyPassword(object sender, RoutedEventArgs e)
    {
        try { Copy(PasswordBox.Text); Say(Phrase.Of("The password is on the clipboard.")); }
        catch (Exception x) when (x is ExternalException) { Say(Phrase.Of("Another program is using the clipboard. Try again.")); }
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        var password = WithLogins.IsChecked == true ? PasswordBox.Text : null;
        if (password is not null && AccountFile.Weakness(password) is { } weak) { Say(weak); PasswordBox.Focus(); return; }
        if (busy || Choose() is not { } file) return;
        busy = true;
        Refresh();
        Say(Phrase.Of(password is null ? "Saving…" : "Saving… This can take a minute or two if limits are being checked."));
        var answer = await model.ExportAccountsAsync(file, lines.Where(l => l.Chosen).Select(l => l.Row).ToList(), password);
        busy = false;
        Refresh();
        Say(answer);
        // It was off meanwhile, which takes the keyboard away from it.
        SaveButton.Focus();
    }

    /// What comes of it, and the password, would be gone with the window.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel |= busy;
        base.OnClosing(e);
    }

    /// Text that Windows keeps out of the clipboard's history and doesn't send to other devices.
    internal static void CopySecret(string text) => Clipboard.SetDataObject(Secret(text), true);
    internal static DataObject Secret(string text)
    {
        var data = new DataObject(DataFormats.UnicodeText, text);
        foreach (var name in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" }) data.SetData(name, new MemoryStream(new byte[4]));
        return data;
    }

    private void Say(string text) => Say(() => text);
    private void Say(Func<string> text)
    {
        Status.Text = (said = text)();
        MainWindow.Announce(Status);
    }
}
