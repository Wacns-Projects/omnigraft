using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The last question before everything goes. It names every account, and a press of Enter too many can't answer it.</summary>
internal partial class EraseDialog : Window
{
    /// The label over the box names it in the same language.
    internal static string Word => Phrase.Of("erase", "the word to type");

    /// <param name="synced">The file that OmniGraft put into the folder that several PCs share, or null.</param>
    public EraseDialog(EraseLook look, string? synced = null)
    {
        InitializeComponent();
        Languages.Dress(this);
        WordLabel.Content = Phrase.Of($"_Type {Word} to go on");
        AutomationProperties.SetName(WordBox, Phrase.Of($"Type {Word} to go on"));
        var own = look.Accounts.Except(look.OnlyListed).ToList();
        var shared = own.Count(a => a.Imported);
        Meaning.Text = (own.Count > 0 ? Phrase.Of("The sign-ins and conversations in these accounts go too.") + " " : "") + Phrase.Of("Until you empty the Recycle Bin you can put the folders back there, but OmniGraft can’t undo this for you.");
        Goes.ItemsSource = Lines(look, own);
        if (look.Bytes > 0) GoesTitle.Text = Phrase.Of($"Goes into the Recycle Bin, {StorageModel.Size(look.Bytes)}");
        Stays.Text = string.Join(" ", new[]
        {
            Phrase.Of("The apps’ own default accounts, and the apps themselves."),
            shared switch { 0 => "", var n => Phrase.Count(n, $"The other tool’s own folder of the imported account.", $"The other tools’ own folders of the {Numbers.Count(n):count} imported accounts.") },
            look.OnlyListed.Count switch { 0 => "", var n => Phrase.Count(n, $"The folder of 1 account that OmniGraft didn’t make. The account leaves the list.", $"The folders of {Numbers.Count(n):count} accounts that OmniGraft didn’t make. The accounts leave the list.") },
            look.Stays switch { 0 => "", var n => Phrase.Count(n, $"1 item in OmniGraft’s folder that isn’t from OmniGraft.", $"{Numbers.Count(n):count} items in OmniGraft’s folder that aren’t from OmniGraft.") },
            synced is null ? "" : Phrase.Of($"The file with this PC’s settings in the folder that your PCs share: {HiddenNames.Folder(synced)}. To remove it, cancel, choose Turn off under Several PCs and then Remove."),
            Phrase.Of("Files you saved outside OmniGraft’s folder, desktop shortcuts you made, and lines you copied into the settings of other programs."),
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
            yield return new(Phrase.Count(app.Count(), $"1 {Providers.Label(app.Key)} account", $"{Numbers.Count(app.Count()):count} {Providers.Label(app.Key)} accounts"), string.Join(Phrase.Comma, app.Select(a => a.Name)));
        if (own.Where(a => a.Imported).ToList() is { Count: > 0 } imported)
            yield return new(Phrase.Count(imported.Count, $"What OmniGraft keeps for 1 imported account", $"What OmniGraft keeps for {Numbers.Count(imported.Count):count} imported accounts"),
                Phrase.Of($"{string.Join(Phrase.Comma, imported.Select(a => $"{Providers.Label(a.Provider)} {a.Name}"))}: the command’s sign-in and conversations, and the account’s own browser."));
        foreach (var its in look.Others)
        {
            var (size, names, more) = (StorageModel.Size(its.Bytes), string.Join(Phrase.Comma, its.Names.Take(6)), its.Names.Count - 6);
            yield return new(its.Account is { } account
                    ? Phrase.Count(its.Files, $"1 file of your own in {Providers.Label(account.Provider)} {account.Name}, {size}", $"{Numbers.Count(its.Files):count} files of your own in {Providers.Label(account.Provider)} {account.Name}, {size}")
                    : Phrase.Count(its.Files, $"1 file of your own in the folder of a removed account, {size}", $"{Numbers.Count(its.Files):count} files of your own in the folder of a removed account, {size}"),
                Phrase.Of("An agent may have saved them there, as the home folder of an account of Antigravity is its own.") + " "
                    + (more > 0 ? Phrase.Count(more, $"Copy what you want to keep first: {names} and 1 more.", $"Copy what you want to keep first: {names} and {Numbers.Count(more):count} more.") : Phrase.Of($"Copy what you want to keep first: {names}.")));
        }
        if (look.LeftFolders > 0) yield return new(Phrase.Count(look.LeftFolders, $"1 folder of a removed account", $"{Numbers.Count(look.LeftFolders):count} folders of removed accounts"), Phrase.Of("With the sign-ins and conversations that are still in them."));
        if (look.Conversations > 0) yield return new(Phrase.Count(look.Conversations, $"1 file with kept or deleted conversations", $"{Numbers.Count(look.Conversations):count} files with kept, deleted or exported conversations"), Phrase.Of("They can be the only copies."));
        yield return new(Phrase.Of("OmniGraft’s own files"), Phrase.Of("Settings, the list of accounts, tags, notes, subscriptions, history of limits and tokens, backups, past dictations, and models for dictation.")
            + (look.OwnNames.Count > 0 ? " " + Phrase.Of($"You chose the folder yourself, so look whether another program has files with these names in it: {string.Join(Phrase.Comma, look.OwnNames)}.") : ""));
    }

    private void WordChanged(object sender, RoutedEventArgs e) => Accept.IsEnabled = WordBox.Text.Trim().Equals(Word, StringComparison.OrdinalIgnoreCase);
    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
