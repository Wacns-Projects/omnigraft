using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>How the command of one account starts. The whole command is shown before it is saved.</summary>
internal partial class StartDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private readonly ObservableCollection<StartVariable> variables = [];
    private Provider App => row.Account.Provider;

    public StartDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        var command = Apps.CliName(App);
        Title = Phrase.Of($"Terminal options of {row.FullName}");
        Scope.Text = Phrase.Of($"For {command} as this account, when OmniGraft opens a terminal, and for “omnigraft run {Providers.Key(App)} {row.Account.Name}” without arguments. Also when a conversation is continued, here or with that command. With other arguments, only yours count. Signing in and the desktop app aren’t changed.");
        OptionsLine.Note = App == Provider.Antigravity ? Phrase.Of("Added behind the command") : Phrase.Of("Added behind the command, such as --model and a name");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        VariableList.ItemsSource = variables;
        LevelChoice.ItemsSource = StartOptions.LevelsOf(App).Select(l => new Choice<string>(l.Key, l.Name)).Prepend(new("", Phrase.Of($"As set in {(App is Provider.Claude or Provider.ChatGpt ? Apps.ProgramName(App) : command)}", "the permission level"))).ToList();
        LevelChoice.SelectedIndex = 0;
        if (LevelChoice.Items.Count == 1) LevelLine.Visibility = Visibility.Collapsed;
        DataObject.AddPastingHandler(ValueBox, Pasted);
        KeyChoice.ItemsSource = StartVariables.KeysOf(row.Account).Select(k => new Choice<string>(k.Name, k.Label)).ToList();
        KeyChoice.SelectedIndex = 0;
        if (KeyChoice.Items.Count == 0) KeyCard.Visibility = Visibility.Collapsed;
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && HasChanges;
        Loaded += async (_, _) => await ReadAsync();
    }

    private async Task ReadAsync()
    {
        try { var start = await model.StartOfAsync(row); await FillNetworksAsync(start.Network); Fill(start); FillServices(await model.ServicesAsync()); }
        catch (Exception e) { Fail(SaveProblem, Problem.Describe(e, Phrase.Of("The options couldn’t be read, so they can’t be changed now."))); return; }
        Parts.IsEnabled = Accept.IsEnabled = true;
        FolderBox.Focus();
        FolderBox.CaretIndex = FolderBox.Text.Length;
    }

    /// The one it is kept to is there too while it is off, or the choice would be lost with the next change. With a new name in Windows it is still the same.
    private async Task FillNetworksAsync(string kept)
    {
        IReadOnlyList<PcNetwork> now = [];
        try { now = await model.NetworksAsync(); }
        catch (GraftException e) { NetworkLine.Note = e.Message; }
        var all = now.Select(n => new Choice<string>(kept.Length > 0 && AccountNetwork.IsOn(kept, [n]) ? kept : n.Key, n.IsVpn ? Phrase.Of($"{n.Name} (VPN)") : n.Name)).Prepend(new("", Phrase.Of("Any network"))).ToList();
        if (kept.Length > 0 && all.All(c => c.Key != kept)) all.Add(new(kept, Phrase.Of($"{AccountNetwork.NameOf(kept) ?? kept} (not connected now)")));
        NetworkChoice.ItemsSource = all;
    }

    private string service = "";
    private string ChosenService => ServiceChoice.SelectedValue as string ?? "";

    /// Also those that don't fit, with why, as somebody would look for them here.
    private void FillServices(ServiceBook book)
    {
        if (App == Provider.Antigravity || row.Account.LimitsOnly) { ServiceCard.Visibility = Visibility.Collapsed; return; }
        whyNot = book.Services.Select(s => (s.Id, Why: ServiceStart.WhyNot(row.Account, s))).Where(s => s.Why is not null).ToDictionary(s => s.Id, s => s.Why!);
        service = book.IdOf(row.Account) ?? "";
        var all = book.Services.Select(s => new Choice<string>(s.Id, s.Name)).Prepend(new("", Phrase.Of("The sign-in of this account"))).ToList();
        if (all.All(c => c.Key != service)) all.Add(new(service, Phrase.Of("A service that was removed")));
        ServiceChoice.ItemsSource = all;
        ServiceChoice.SelectedValue = service;
        ServiceLine.Note = NoteOfService();
    }

    private Dictionary<string, string> whyNot = [];
    private string NoteOfService() => whyNot.TryGetValue(ChosenService, out var why) ? why : ChosenService.Length > 0 ? Phrase.Of("Counts for every start of the command, also with arguments. The service is paid by itself, and the limits here are still those of the sign-in")
        : ServiceChoice.Items.Count == 1 ? Phrase.Of("Add a service with a key of its own in Settings, under API services, to choose it here") : Phrase.Of("Or an API service with a key of its own");
    private void ServiceChosen(object sender, SelectionChangedEventArgs e) => ServiceLine.Note = NoteOfService();

    /// As it was saved.
    private string folder = "";
    private AccountStart begun = new();
    private bool HasChanges => Parts.IsEnabled && (!Accept.IsEnabled || ChosenService != service || NameBox.Text.Length + ValueBox.Password.Length + KeyBox.Password.Length > 0 || !variables.SequenceEqual(begun.Variables) || Chosen with { Variables = begun.Variables } != begun);

    private void Fill(AccountStart start)
    {
        (FolderBox.Text, OptionsBox.Text, ProxyBox.Text) = (start.Folder, start.Options, start.Proxy);
        NetworkChoice.SelectedValue = start.Network;
        folder = start.Folder;
        if (!StartOptions.IsKnown(App, start.Level))
        {
            LevelChoice.ItemsSource = LevelChoice.Items.Cast<Choice<string>>().Append(new(start.Level, Phrase.Of("Set by a newer version"))).ToList();
            LevelLine.Visibility = Visibility.Visible;
        }
        LevelChoice.SelectedValue = start.Level;
        variables.Clear();
        foreach (var variable in start.Variables) variables.Add(variable);
        begun = Chosen;
        ShowCommand();
    }

    private AccountStart Chosen => new() { Folder = FolderBox.Text.Trim().Trim('"'), Options = OptionsBox.Text.Trim(), Level = LevelChoice.SelectedValue as string ?? "", Proxy = ProxyBox.Text.Trim(), Network = NetworkChoice.SelectedValue as string ?? "", Variables = [.. variables] };

    private void FolderTyped(object sender, TextChangedEventArgs e) { FolderProblem.Visibility = Visibility.Collapsed; ShowCommand(); }
    private void Typed(object sender, RoutedEventArgs e)
    {
        ShowCommand();
        // With large text it is below what is on screen, and it should be seen before Save. Later, because the box first scrolls to itself.
        if (OptionsBox.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(() => CommandText.BringIntoView(), DispatcherPriority.Background);
    }

    private void ShowCommand()
    {
        // While the window is being made.
        if (RunText is null) return;
        var chosen = Chosen;
        // One of a newer version is kept, and what is typed is judged without it.
        var isKnown = StartOptions.IsKnown(App, chosen.Level);
        LevelLine.Note = isKnown ? Phrase.Of("Only levels that ask you first or only read are offered") : Phrase.Of("This version doesn’t know the level, so the command won’t start. Choose another one, or update OmniGraft.");
        var options = StartOptions.Of(App, chosen.Options, isKnown ? chosen.Level : "");
        var news = options.Problem ?? options.Warning ?? "";
        CautionSign.Visibility = options.Problem is null ? Visibility.Visible : Visibility.Collapsed;
        OptionsNews.Visibility = news.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (news != OptionsText.Text)
        {
            OptionsText.Text = news;
            if (news.Length > 0) MainWindow.Announce(OptionsText);
        }
        CommandText.Text = !isKnown ? Phrase.Of("The permission level above can’t be used by this version.") : options.Problem is null ? AccountStarts.Preview(row.Account, chosen) : Phrase.Of("The options above can’t be used yet.");
        RunText.Text = (chosen.Folder.Length > 0 ? Phrase.Of($"In {chosen.Folder}.") : Phrase.Of("In your own user folder."))
            + (variables.Count == 0 ? "" : " " + Phrase.Of($"With {string.Join(Phrase.Comma, variables.Select(v => v.Name))}, values hidden."))
            + " " + Phrase.Of("A conversation that goes on has its ID before these options.");
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder in which the terminal starts") };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private async void FindProxy(object sender, RoutedEventArgs e)
    {
        FindButton.IsEnabled = false;
        var found = await model.FindProxiesAsync();
        FindButton.IsEnabled = true;
        if (found.Count > 0) ProxyBox.Text = found[0];
        Fail(ProxyText, found.Count == 0 ? Phrase.Of("No proxy answers at the usual places on this PC. Start its program, or type the address it shows.")
            : found.Count == 1 ? Phrase.Of($"Found {found[0]}. It counts once you save.") : Phrase.Of($"Found {string.Join(Phrase.Comma, found)}. The first one counts once you save."));
    }

    private void AddWithEnter(object sender, KeyEventArgs e)
    {
        // An empty line leaves Enter to Save.
        if (e.Key != Key.Enter || NameBox.Text.Length + ValueBox.Password.Length == 0) return;
        e.Handled = true;
        TryAdd();
    }

    /// The box has one line and would keep only the first one, where nobody can see it.
    private void Pasted(object sender, DataObjectPastingEventArgs e)
    {
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is not string text || !StartVariables.HasLineBreak(text)) return;
        e.CancelCommand();
        Fail(VariableProblem, StartVariables.ProblemOfValue(text)!);
    }

    private void NameRemove(object sender, RoutedEventArgs e) =>
        AutomationProperties.SetName((DependencyObject)sender, Phrase.Of($"Remove the variable {((StartVariable)((FrameworkElement)sender).DataContext).Name}"));

    private void AddKey(object sender, RoutedEventArgs e) => TryAddKey();

    /// Takes the place of another key, as only one can count.
    internal bool TryAddKey()
    {
        if (StartVariables.ProblemOfValue(KeyBox.Password.Trim()) is { } problem) { Fail(KeyProblem, problem); KeyBox.Focus(); return false; }
        foreach (var other in variables.Where(v => StartVariables.IsKey(v.Name, row.Account)).ToList()) variables.Remove(other);
        variables.Add(new((string)KeyChoice.SelectedValue, KeyBox.Password.Trim()));
        KeyBox.Clear();
        ShowCommand();
        Fail(KeyProblem, Phrase.Of("Added to the variables below. It counts once you save."));
        return true;
    }

    private void AddVariable(object sender, RoutedEventArgs e) => TryAdd();

    internal bool TryAdd()
    {
        var name = NameBox.Text.Trim();
        var problem = StartVariables.Problem(name, row.Account) ?? StartVariables.ProblemOfValue(ValueBox.Password)
            ?? (variables.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ? Phrase.Of($"{name} is in the list already. Remove it first to give it another value.")
                : variables.Count >= StartVariables.Most ? Phrase.Count(StartVariables.Most, $"At most 1 variable fits.", $"At most {Numbers.Count(StartVariables.Most):count} variables fit.") : null);
        if (problem is not null) { Fail(VariableProblem, problem); return false; }
        variables.Add(new(name, ValueBox.Password));
        NameBox.Clear();
        ValueBox.Clear();
        VariableProblem.Visibility = Visibility.Collapsed;
        ShowCommand();
        NameBox.Focus();
        return true;
    }

    private void RemoveVariable(object sender, RoutedEventArgs e)
    {
        variables.Remove((StartVariable)((FrameworkElement)sender).DataContext);
        ShowCommand();
        // The button is gone.
        NameBox.Focus();
    }

    private async void AcceptClick(object sender, RoutedEventArgs e) => await SaveAsync();

    internal async Task SaveAsync()
    {
        SaveProblem.Visibility = Visibility.Collapsed;
        // Typed and not added yet, which would be lost.
        if (NameBox.Text.Length + ValueBox.Password.Length > 0 && !TryAdd()) return;
        if (KeyBox.Password.Length > 0 && !TryAddKey()) return;
        var chosen = Chosen;
        if (chosen.Folder.Length > 0 && chosen.Folder != folder && await model.FolderProblemAsync(chosen.Folder) is { } wrong) { Fail(FolderProblem, $"{wrong} {Phrase.Of("Nothing was saved.")}"); FolderBox.Focus(); return; }
        if (StartOptions.Of(App, chosen.Options, StartOptions.IsKnown(App, chosen.Level) ? chosen.Level : "").Problem is not null) { OptionsBox.Focus(); OptionsText.BringIntoView(); MainWindow.Announce(OptionsText); return; }
        if (ChosenService != service && whyNot.TryGetValue(ChosenService, out var why)) { Fail(SaveProblem, why); ServiceChoice.Focus(); return; }
        if (LocalProxy.Problem(chosen.Proxy) is { } odd) { Fail(ProxyText, odd); ProxyBox.Focus(); return; }
        Accept.IsEnabled = false;
        var problem = await model.SaveStartAsync(row, chosen);
        if (problem is null && ChosenService != service) problem = await model.UseServiceAsync(row, ChosenService.Length > 0 ? ChosenService : null);
        Accept.IsEnabled = true;
        if (problem is null) Close(); else Fail(SaveProblem, problem);
    }

    /// For pictures.
    internal void Show(string options) => Loaded += async (_, _) => { while (!Parts.IsEnabled) await Task.Delay(10); OptionsBox.Focus(); OptionsBox.Text = options; };

    internal void ShowPasted(string text) => Loaded += async (_, _) =>
    {
        while (!Parts.IsEnabled) await Task.Delay(10);
        NameBox.Text = "MY_CERTIFICATE";
        ValueBox.Focus();
        ValueBox.RaiseEvent(new DataObjectPastingEventArgs(new DataObject(text), false, DataFormats.UnicodeText));
    };

    private void Fail(TextBlock place, string problem)
    {
        (place.Text, place.Visibility) = (problem, Visibility.Visible);
        UpdateLayout();
        place.BringIntoView();
        MainWindow.Announce(place);
    }
}
