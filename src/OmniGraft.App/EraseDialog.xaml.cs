using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The last question before everything goes. It names every account, and a press of Enter too many can't answer it.</summary>
internal partial class EraseDialog : Window
{
    internal const string Word = "erase";

    /// <param name="synced">The file that OmniGraft put into the folder that several PCs share, or null.</param>
    public EraseDialog(EraseLook look, string? synced = null)
    {
        InitializeComponent();
        var own = look.Accounts.Except(look.OnlyListed).ToList();
        var shared = own.Count(a => a.Imported);
        Meaning.Text = (own.Count > 0 ? "The sign-ins and conversations in these accounts go too. " : "") + "Until you empty the Recycle Bin you can put the folders back there, but OmniGraft can’t undo this for you.";
        Goes.ItemsSource = Lines(look, own);
        if (look.Bytes > 0) GoesTitle.Text += $", {StorageModel.Size(look.Bytes)}";
        Stays.Text = string.Join(" ", new[]
        {
            "The apps’ own default accounts, and the apps themselves.",
            shared switch { 0 => "", 1 => "The other tool’s own folder of the imported account.", var n => $"The other tools’ own folders of the {n} imported accounts." },
            look.OnlyListed.Count switch { 0 => "", var n => Phrase.Count(n, $"The folder of 1 account that OmniGraft didn’t make. The account leaves the list.", $"The folders of {Numbers.Count(n):count} accounts that OmniGraft didn’t make. The accounts leave the list.") },
            look.Stays switch { 0 => "", 1 => "1 item in OmniGraft’s folder that isn’t from OmniGraft.", var n => $"{Numbers.Count(n)} items in OmniGraft’s folder that aren’t from OmniGraft." },
            synced is null ? "" : Phrase.Of($"The file with this PC’s settings in the folder that your PCs share: {HiddenNames.Folder(synced)}. To remove it, cancel, choose Turn off under Several PCs and then Remove."),
            "Files you saved outside OmniGraft’s folder, desktop shortcuts you made, and lines you copied into the settings of other programs.",
        }.Where(t => t.Length > 0));
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 460);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => Cancel.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    private static IEnumerable<RestoreAccountLine> Lines(EraseLook look, IReadOnlyList<Account> own)
    {
        foreach (var app in own.Where(a => !a.Imported).GroupBy(a => a.Provider))
            yield return new(app.Count() == 1 ? $"1 {Providers.Label(app.Key)} account" : $"{app.Count()} {Providers.Label(app.Key)} accounts", string.Join(", ", app.Select(a => a.Name)));
        if (own.Where(a => a.Imported).ToList() is { Count: > 0 } imported)
            yield return new(imported.Count == 1 ? "What OmniGraft keeps for 1 imported account" : $"What OmniGraft keeps for {imported.Count} imported accounts", $"{string.Join(", ", imported.Select(a => $"{Providers.Label(a.Provider)} {a.Name}"))}: the command’s sign-in and conversations, and the account’s own browser.");
        foreach (var its in look.Others)
            yield return new($"{(its.Files == 1 ? "1 file" : $"{Numbers.Count(its.Files)} files")} of your own in {(its.Account is { } account ? $"{Providers.Label(account.Provider)} {account.Name}" : "the folder of a removed account")}, {StorageModel.Size(its.Bytes)}",
                $"An agent may have saved them there, as the home folder of an account of Antigravity is its own. Copy what you want to keep first: {string.Join(", ", its.Names.Take(6))}{(its.Names.Count > 6 ? $" and {Numbers.Count(its.Names.Count - 6)} more" : "")}.");
        if (look.LeftFolders > 0) yield return new(look.LeftFolders == 1 ? "1 folder of a removed account" : $"{look.LeftFolders} folders of removed accounts", "With the sign-ins and conversations that are still in them.");
        if (look.Conversations > 0) yield return new(look.Conversations == 1 ? "1 file with kept or deleted conversations" : $"{Numbers.Count(look.Conversations)} files with kept, deleted or exported conversations", "They can be the only copies.");
        yield return new("OmniGraft’s own files", "Settings, the list of accounts, tags, notes, subscriptions, history of limits and tokens, backups, and models for dictation."
            + (look.OwnNames.Count > 0 ? $" You chose the folder yourself, so look whether another program has files with these names in it: {string.Join(", ", look.OwnNames)}." : ""));
    }

    private void WordChanged(object sender, RoutedEventArgs e) => Accept.IsEnabled = WordBox.Text.Trim().Equals(Word, StringComparison.OrdinalIgnoreCase);
    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
