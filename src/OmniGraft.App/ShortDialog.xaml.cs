using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What a screen reader says of the button that unties a folder.</summary>
internal sealed class UntieName : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Phrase.Of($"Untie {value}");
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>How an account is used from the person's own terminals: by a word of its own, and by the folder they work in. Everything counts at once.</summary>
internal partial class ShortDialog : Window
{
    public static IValueConverter UntieName { get; } = new UntieName();
    private readonly MainModel model;
    private readonly AccountRow row;
    private ShortLook? look;
    private ShortLook? itself;
    private bool isBusy;
    /// What the box was last filled with.
    private string filled = "";
    /// The news about a tied folder, while it stands there. It names another account.
    private Func<string>? tied;
    private string Run => $"omnigraft run {Providers.Key(row.Account.Provider)}";
    private string Command => Apps.CliName(row.Account.Provider);

    public ShortDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = Phrase.Of($"Short command and project folders of {row.FullName}");
        WordLine.Note = Phrase.Of($"Starts {Command} as this account from any terminal. Plain “{Command}” doesn’t change");
        FolderLine.Note = Phrase.Of($"In them and in all below, “{Run}” uses this account when you name none. Plain “{Command}” doesn’t change");
        PreferLine.Note = Phrase.Of($"In every folder that is tied to no account, “{Run}” uses this one. One account of each app can have this");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What was typed, and the answer to what is under way, stay under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (isBusy || WordBox.Text != filled);
        void Again() { if (tied is not null) FolderNews.Text = tied(); }
        model.NamesChanged += Again;
        Closed += (_, _) => model.NamesChanged -= Again;
        Parts.IsEnabled = false;
        Loaded += async (_, _) =>
        {
            await ShowWordAsync(fill: true);
            await ShowFoldersAsync();
            await ShowItselfAsync();
            await ShowPreferredAsync();
            Parts.IsEnabled = true;
            WordBox.Focus();
            WordBox.CaretIndex = WordBox.Text.Length;
        };
    }

    private async Task ShowWordAsync(bool fill)
    {
        try { look = await model.ShortOfAsync(row); }
        catch (Exception e)
        {
            look = null;
            Say(WordText, Problem.Describe(e, Phrase.Of("The short command couldn’t be read.")));
            (WordBox.IsEnabled, SaveButton.IsEnabled) = (false, false);
            return;
        }
        // A name that could be used stands there already, and nothing is made before Save.
        if (fill) WordBox.Text = filled = look.Word.Length > 0 ? look.Word : look.Suggested;
        FolderText.Text = look.Folder;
        ShowState();
    }

    private void ShowState()
    {
        if (look is null) return;
        var has = look.Word.Length > 0;
        RemoveButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = !has || look.Problem is not null || !WordBox.Text.Trim().Equals(look.Word, StringComparison.OrdinalIgnoreCase);
        PathLine.Visibility = has && !look.IsFound ? Visibility.Visible : Visibility.Collapsed;
        PathButton.Visibility = look.CanAdd ? Visibility.Visible : Visibility.Collapsed;
        if (!look.CanAdd) PathLine.Note = Phrase.Of("This OmniGraft has a folder of its own, so it leaves your PATH alone. Add this folder to it yourself.");
        Say(WordText, !has ? "" : look.Problem ?? (look.IsFound ? Phrase.Of($"{look.Word} works in every terminal you open from now on.") : Phrase.Of($"{look.Word} is saved, but terminals don’t find it yet.")));
    }

    private void Typed(object sender, TextChangedEventArgs e) => ShowState();

    /// A key that is held presses again and again, by then a button that has another meaning, such as the one that changes the PATH.
    private void IgnoreHeld(object sender, KeyEventArgs e) => e.Handled = IsHeldPress(e.Key, e.IsRepeat, e.OriginalSource is TextBox { IsReadOnly: false });

    /// Alt and a letter, and outside of a text box also the letter alone, press a button too.
    internal static bool IsHeldPress(Key key, bool isRepeat, bool isTyping) => isRepeat && (key is Key.Enter or Key.System || !isTyping && key is >= Key.A and <= Key.Z);

    private void SaveWithEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !SaveButton.IsEnabled) return;
        e.Handled = true;
        SaveWord(sender, e);
    }

    private async void SaveWord(object sender, RoutedEventArgs e) => await SaveAsync();
    private async void RemoveWord(object sender, RoutedEventArgs e) => await RemoveAsync();
    private async void AddToPath(object sender, RoutedEventArgs e) => await AddToPathAsync();
    private async void SetItself(object sender, RoutedEventArgs e) => await SetItselfAsync();
    private async void Untie(object sender, RoutedEventArgs e) => await UntieAsync(((FolderLine)((FrameworkElement)sender).DataContext).Folder);

    private async void Browse(object sender, RoutedEventArgs e)
    {
        if (isBusy) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder to tie to this account") };
        // Its window must not close under it when names are hidden.
        isBusy = true;
        bool isChosen;
        try { isChosen = dialog.ShowDialog(this) == true; }
        finally { isBusy = false; }
        if (isChosen) await TieAsync(dialog.FolderName);
    }

    internal Task SaveAsync() => OnceAsync(async () =>
    {
        if (await model.SetShortAsync(row, WordBox.Text, look?.Word ?? "") is { } problem)
        {
            // It may be another one by now. What was typed stays, to be saved over that one if the person wants to.
            await ShowWordAsync(fill: false);
            Tell(WordText, problem);
            WordBox.Focus();
            return;
        }
        await ShowWordAsync(fill: true);
        await ShowItselfAsync();
        Tell(WordText, WordText.Text);
        // Save is off now. Never on to the button for the PATH, as a second Enter would be a yes to what nobody has read yet.
        WordBox.Focus();
        if (!PathLine.IsVisible) return;
        PathLine.BringIntoView();
        MainWindow.Tell(WordBox, $"{PathLine.Text}. {PathLine.Note} {FolderText.Text}");
    });

    internal Task RemoveAsync() => OnceAsync(async () =>
    {
        var word = look?.Word;
        if (await model.SetShortAsync(row, null, word ?? "") is { } problem) { await ShowWordAsync(fill: true); Tell(WordText, problem); return; }
        await ShowWordAsync(fill: true);
        await ShowItselfAsync();
        Tell(WordText, Phrase.Of($"Removed {word}."));
        // The button is gone.
        WordBox.Focus();
    });

    internal Task AddToPathAsync() => OnceAsync(async () =>
    {
        PathProblem.Visibility = Visibility.Collapsed;
        if (await model.AddShortsToPathAsync() is { } problem) { Tell(PathProblem, problem); return; }
        await ShowWordAsync(fill: false);
        await ShowItselfAsync();
        Tell(WordText, WordText.Text);
        WordBox.Focus();
    });

    private async Task ShowFoldersAsync()
    {
        try
        {
            var (own, _) = await model.TiedFoldersAsync(row, []);
            FolderList.ItemsSource = own.Select(f => new FolderLine(f.Folder, f.Problem)).ToList();
        }
        catch (Exception e)
        {
            AddButton.IsEnabled = false;
            Say(FolderNews, Problem.Describe(e, Phrase.Of("The project folders couldn’t be read.")));
        }
    }

    private async Task ShowPreferredAsync()
    {
        try { PreferBox.IsChecked = await model.IsPreferredAsync(row); }
        catch (Exception e)
        {
            PreferBox.IsEnabled = false;
            Say(PreferText, Problem.Describe(e, Phrase.Of("This couldn’t be read.")));
        }
    }

    private async void Prefer(object sender, RoutedEventArgs e) => await PreferAsync(PreferBox.IsChecked == true);
    internal Task PreferAsync(bool on) => OnceAsync(async () =>
    {
        var problem = await model.PreferAsync(row, on);
        await ShowPreferredAsync();
        if (problem is null) Say(PreferText, ""); else Tell(PreferText, problem);
    });

    private async Task ShowItselfAsync()
    {
        try { itself = await model.ItselfShortAsync(); }
        // The short command above says what is wrong with the list.
        catch (Exception) { itself = null; }
        ItselfLine.Visibility = itself is null or { Word: "", Elsewhere: not null } ? Visibility.Collapsed : Visibility.Visible;
        if (itself is null) return;
        var (asks, isOther) = (Asks(itself), itself.Elsewhere is not null);
        ItselfLine.Text = Phrase.Of(isOther ? "Terminals find another omnigraft" : asks || !itself.IsFound ? "Let terminals find omnigraft" : "Terminals find omnigraft");
        ItselfLine.Note = isOther ? Phrase.Of($"It isn’t OmniGraft’s own, so “{Run}” may not work as described here. Take the other one out of your PATH, or remove this word")
            : !asks ? itself.IsFound ? Phrase.Of($"“{Run}” works in every terminal you open from now on") : Phrase.Of("This OmniGraft has a folder of its own, so it leaves your PATH alone. Add this folder to it yourself.")
            : itself.IsFound ? Phrase.Of($"Until then, “{Run}” doesn’t work in your terminals. OmniGraft can put the word omnigraft into its folder for short commands, which terminals search already.")
            : itself.CanAdd ? Phrase.Of($"Until then, “{Run}” doesn’t work in your terminals. OmniGraft can put the word omnigraft into its folder for short commands, and add that folder at the end of your PATH, the list of folders that terminals search. Everything else in it stays as it is.")
            : Phrase.Of($"Until then, “{Run}” doesn’t work in your terminals. OmniGraft can put the word omnigraft into its folder for short commands. You then add that folder to your PATH yourself.");
        ItselfFolder.Text = itself.Folder;
        ItselfFolder.Visibility = itself.IsFound || isOther ? Visibility.Collapsed : Visibility.Visible;
        ItselfButton.Content = Phrase.Of(asks ? itself.IsFound || !itself.CanAdd ? "Add the word _omnigraft" : "Add _omnigraft and this folder to my PATH" : "Remove the word _omnigraft");
        System.Windows.Automation.AutomationProperties.SetName(ItselfButton, ((string)ItselfButton.Content).Replace("_", ""));
        Say(ItselfText, itself.Problem ?? "");
    }

    /// Whether the button makes omnigraft work, and doesn't take it away. A missing file is made again. Another omnigraft that comes first stays first, whatever is added.
    private static bool Asks(ShortLook its) => its.Word.Length == 0 || its.Elsewhere is null && (its.Problem is not null || !its.IsFound && its.CanAdd);

    internal Task SetItselfAsync() => OnceAsync(async () =>
    {
        if (itself is null) return;
        var asks = Asks(itself);
        var adds = asks && !itself.IsFound && itself.CanAdd;
        var problem = await model.SetItselfShortAsync(asks);
        // The button named the folder, so pressing it was the yes.
        if (problem is null && adds) problem = await model.AddShortsToPathAsync();
        await ShowWordAsync(fill: false);
        await ShowItselfAsync();
        // Without the word the line goes when terminals find another omnigraft.
        var place = ItselfLine.Visibility == Visibility.Visible ? ItselfText : FolderNews;
        Tell(place, problem ?? (!asks ? Phrase.Of("Removed the word omnigraft.") : itself?.Problem ?? (itself?.IsFound == true ? Phrase.Of("Open a new terminal to use omnigraft.") : Phrase.Of("The word omnigraft is there. Terminals find it once this folder is in your PATH."))));
        // Not on the button, which does something else by now.
        place.Focus();
    });

    internal Task TieAsync(string folder) => OnceAsync(async () =>
    {
        var (problem, from) = await model.TieProjectAsync(row, folder);
        if (problem is not null) { Tell(FolderNews, problem); return; }
        await ShowFoldersAsync();
        string News()
        {
            var names = from.Select(n => HiddenNames.Name(row.Provider, n, null)).ToList();
            var done = Phrase.Of($"Tied {folder}.");
            return names.Count == 0 ? done : done + " " + Phrase.Of($"It was tied to {names.Skip(1).Aggregate(Phrase.Of($"“{names[0]}”"), (all, name) => Phrase.Of($"{all} and “{name}”"))} until now.");
        }
        Tell(FolderNews, News());
        tied = News;
    });

    internal Task UntieAsync(string folder) => OnceAsync(async () =>
    {
        if (await model.UntieProjectAsync(row, folder) is { } problem) { await ShowFoldersAsync(); Tell(FolderNews, problem); AddButton.Focus(); return; }
        await ShowFoldersAsync();
        Tell(FolderNews, Phrase.Of($"Untied {folder}."));
        // The button is gone.
        AddButton.Focus();
    });

    private async Task OnceAsync(Func<Task> change)
    {
        if (isBusy) return;
        isBusy = true;
        try { await change(); }
        finally { isBusy = false; }
    }

    private void Say(TextBlock place, string text)
    {
        if (place == FolderNews) tied = null;
        (place.Text, place.Visibility) = (text, text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
    }

    private void Tell(TextBlock place, string text)
    {
        Say(place, text);
        UpdateLayout();
        place.BringIntoView();
        MainWindow.Announce(place);
    }
}
