using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Asks for a name, and for a new account also which app it is for.</summary>
internal partial class NameDialog : Window
{
    private readonly Func<string, Task<string?>> save;
    /// Comes once this window is closed.
    private Action? next;
    private string begun = "";
    /// Only for a new account.
    private MainModel? model;

    private NameDialog(Window? owner, string title, string accept, Func<string, Task<string?>>? save)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        Accept.Content = accept;
        this.save = save ?? AddAsync;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(420 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (!Accept.IsEnabled || NameBox.Text != begun);
        Loaded += (_, _) => { begun = NameBox.Text; NameBox.Focus(); NameBox.SelectAll(); };
    }

    public static NameDialog Add(Window? owner, MainModel model)
    {
        var dialog = new NameDialog(owner, "Add account", "Add and open", null) { model = model };
        foreach (var group in model.Groups)
            dialog.AppChoice.Items.Add(new ComboBoxItem { Content = group.LabelAndState, Tag = group });
        dialog.AppChoice.SelectedIndex = 0;
        dialog.FromFile.Visibility = Visibility.Visible;
        return dialog;
    }

    /// For a picture.
    internal static NameDialog AddTo(Provider app, MainModel model)
    {
        var dialog = Add(null, model);
        dialog.AppChoice.SelectedItem = dialog.AppChoice.Items.Cast<ComboBoxItem>().First(i => ((AppGroup)i.Tag).Provider == app);
        return dialog;
    }

    public static NameDialog Rename(Window owner, MainModel model, AccountRow row)
    {
        var dialog = new NameDialog(owner, $"Rename {row.FullName}", "Rename", name => model.RenameAsync(row, name));
        dialog.AppPart.Visibility = Visibility.Collapsed;
        dialog.NameBox.Text = row.RealName;
        dialog.Hint.Text = row.CanOpen ? "Only the name changes. The account stays signed in." : "Only the name in OmniGraft changes, not the folder.";
        return dialog;
    }

    /// Save hands back what went wrong, or null.
    public static NameDialog RenameChat(Window owner, ChatRow row, Func<string, string?> save)
    {
        var dialog = new NameDialog(owner, "Rename conversation", "Rename", name => Task.FromResult(save(ChatNote.Tidy(name, ChatNote.LongestName))));
        dialog.AppPart.Visibility = Visibility.Collapsed;
        (dialog.NameBox.MaxLength, dialog.NameBox.Text) = (ChatNote.LongestName, row.Chat.Title);
        AutomationProperties.SetHelpText(dialog.NameBox, "");
        dialog.Hint.Text = "Only the name in OmniGraft changes, not in the app. Leave it empty for the app’s own title.";
        return dialog;
    }

    /// Shows the tags all of them have. Those that are taken out go from each, and the others of one stay.
    public static NameDialog TagChats(Window owner, IReadOnlyList<ChatRow> rows, IReadOnlyList<string> known, Func<IReadOnlyList<string>, IReadOnlyList<string>, string?> save)
    {
        var shared = rows.Select(r => r.Note.Tags.AsEnumerable()).Aggregate((a, b) => a.Intersect(b, StringComparer.CurrentCultureIgnoreCase)).ToList();
        var dialog = new NameDialog(owner, rows.Count == 1 ? "Tags" : $"Tags of {Numbers.Count(rows.Count)} conversations", "Save", text =>
        {
            var tags = ChatNote.TagsIn(text);
            return Task.FromResult(save(tags, shared.Except(tags, StringComparer.CurrentCultureIgnoreCase).ToList()));
        });
        dialog.AppPart.Visibility = Visibility.Collapsed;
        (dialog.NameLabel.Content, dialog.NameBox.MaxLength, dialog.NameBox.Text) = ("_Tags, with commas between them", 500, string.Join(", ", shared));
        AutomationProperties.SetName(dialog.NameBox, "Tags, with commas between them");
        dialog.Hint.Text = string.Join(" ", new[] { rows.Count > 1 ? "Only the tags that all of them have are shown, and others stay." : "", known.Count > 0 ? $"Used before: {string.Join(", ", known.Take(20))}." : "", "They are only in OmniGraft." }.Where(t => t.Length > 0));
        AutomationProperties.SetHelpText(dialog.NameBox, dialog.Hint.Text);
        return dialog;
    }

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var owner = Owner;
        Close();
        if (!HiddenNames.MayShowReal(owner)) return;
        new ImportAccountsDialog((MainModel)owner.DataContext) { Owner = owner }.ShowDialog();
    }

    private void FolderClick(object sender, RoutedEventArgs e)
    {
        var (owner, app, name) = (Owner, Chosen.Provider, NameBox.Text);
        Close();
        if (!HiddenNames.MayShowReal(owner)) return;
        new FolderDialog((MainModel)owner.DataContext, app, name) { Owner = owner }.ShowDialog();
    }

    private async Task<string?> AddAsync(string name)
    {
        var (owner, model) = (Owner, (MainModel)Owner.DataContext);
        if (!SignsIn) return await model.AddAsync(Chosen.Provider, name);
        var (row, problem) = await model.AddOnlyAsync(Chosen.Provider, name);
        if (row is not null) next = () => new BrowserSignInDialog(owner, new(model, row)).ShowDialog();
        return problem;
    }

    private bool SignsIn => InTerminal && Chosen.Installed || AppParts.SignsInHere(Chosen.Provider) && model!.CanSignIn;
    private bool InTerminal => !AppParts.HasDesktop(Chosen.Provider);

    private AppGroup Chosen => (AppGroup)((ComboBoxItem)AppChoice.SelectedItem).Tag;

    /// What was typed waits below it.
    private void ShowInstall(object sender, RoutedEventArgs e) { if (HiddenNames.MayShowReal(this)) new CommandsDialog(model!, Chosen.Provider) { Owner = this }.ShowDialog(); }

    private void AppChanged(object sender, SelectionChangedEventArgs e)
    {
        HowToInstall.Visibility = InTerminal && !Chosen.Installed ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(HowToInstall, $"Show how to install {Apps.ProgramName(Chosen.Provider)}");
        FromFolder.Visibility = AppParts.CanUseFolder(Chosen.Provider) ? Visibility.Visible : Visibility.Collapsed;
        if (SignsIn)
        {
            Accept.Content = "Add and sign in";
            if (InTerminal)
            {
                Hint.Text = $"Next, you sign in in a terminal, and the account stays signed in. The sign-in that {Chosen.Label} already has on this PC isn’t copied, as two copies would sign each other out.{(Chosen.HasOther ? $" This is for {Apps.ProgramName(Chosen.Provider)}. The {Chosen.Label} app for Windows can’t be opened as an account yet." : "")}";
                return;
            }
            Hint.Text = $"{Chosen.Missing} Next, you sign in with your browser, and the account stays signed in.{(Chosen.Installed ? " You can also cancel that, open the account and sign in there." : "")}".TrimStart();
            return;
        }
        Accept.Content = Chosen.Installed ? "Add and open" : "Add";
        Hint.Text = Chosen.Installed
            ? $"{Chosen.Label} opens in a new window: sign in there once, and it stays signed in. {SignIn.Caution(Chosen.Provider)}".TrimEnd()
            : $"{Chosen.Missing} You can add the account now and {(InTerminal ? "sign in once the command is installed" : "open it once the app is installed")}.";
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = false;
        var problem = await save(NameBox.Text);
        Accept.IsEnabled = true;
        if (problem is null)
        {
            Close();
            next?.Invoke();
            return;
        }
        Problem.Text = problem;
        Problem.Visibility = Visibility.Visible;
        MainWindow.Announce(Problem);
        NameBox.Focus();
        NameBox.SelectAll();
    }
}
