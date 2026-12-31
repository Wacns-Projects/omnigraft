using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Asks which account a link from the browser is for. Nothing is chosen at first, as a guess could sign the wrong account in. It knows nothing of the link itself.</summary>
internal partial class AppLinkDialog : Window
{
    private readonly MainModel model;
    private readonly LinkApp app;
    private readonly IReadOnlyList<Account> waiting;

    public AppLinkDialog(MainModel model, LinkApp app, IReadOnlyList<Account> waiting)
    {
        (this.model, this.app, this.waiting) = (model, app, waiting);
        var name = AppLinks.NameOf(app);
        InitializeComponent();
        Languages.Dress(this);
        (Title, Question.Text, Intro.Text, Caution.Text, CancelText.Text) = app == LinkApp.Claude
            ? (Phrase.Of("Claude link"), Phrase.Of("Which Claude did you start this in?"),
                Phrase.Of("Your browser has an answer for Claude, such as a sign-in. More than one Claude can have asked for it, and the link doesn’t say which."),
                Phrase.Of("Choose only the window you came from. Another one could be signed in to the wrong account."),
                Phrase.Of("If you cancel, nothing is passed on, and you can start again in Claude."))
            : app == LinkApp.ClaudeCode
            ? (Phrase.Of($"{name} link"), Phrase.Of("Which account should Claude Code use?"),
                Phrase.Of("A link opens Claude Code in a new terminal, such as from a website. It doesn’t say which of your accounts is meant."),
                Phrase.Of("If you clicked nothing that should open Claude Code, cancel. The link can put words in the prompt. Read them before you press Enter there."),
                Phrase.Of("If you cancel, no terminal opens, and you can use the link again."))
            : (Phrase.Of($"{name} link"), Phrase.Of($"Which {name} is this link for?"),
                Phrase.Of($"Your browser opens {name}, such as after a sign-in or with a prompt from a website. More than one account is open, and the link doesn’t say which is meant."),
                Phrase.Of($"After a sign-in, choose the window you came from. If you clicked nothing that should open {name}, cancel."),
                Phrase.Of("If you cancel, nothing is passed on, and you can use the link again."));
        AutomationProperties.SetName(Choices, Question.Text);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(480 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        ShowChoices();
        // The browser is in front. Windows lets the program that it has just started come before it.
        Loaded += (_, _) => { Activate(); if (HiddenPart.IsVisible) ShowButton.Focus(); else FocusFirst(); };
    }

    public Account? Chosen { get; private set; }

    /// A number in place of a name could be another account's in the open OmniGraft.
    private void ShowChoices()
    {
        var hides = HiddenNames.Hides;
        HiddenPart.Visibility = hides ? Visibility.Visible : Visibility.Collapsed;
        Choices.Visibility = hides ? Visibility.Collapsed : Visibility.Visible;
        Choices.ItemsSource = hides ? null : waiting.Append(Account.Default(AppLinks.ProviderOf(app))).Select(a => new AccountRow(a, true)).ToList();
    }

    private void ShowNames(object sender, RoutedEventArgs e)
    {
        // Only here: the settings of this model are saved nowhere.
        model.HideNames = false;
        ShowChoices();
        UpdateLayout();
        FocusFirst();
    }

    private void FocusFirst() => AccountsPage.Parts(Choices).OfType<RadioButton>().FirstOrDefault()?.Focus();

    private void Choose(object sender, RoutedEventArgs e)
    {
        Chosen = ((AccountRow)((FrameworkElement)sender).DataContext).Account;
        PassButton.IsEnabled = true;
    }

    private void PassOn(object sender, RoutedEventArgs e)
    {
        // Once this closes, Windows puts what was behind it in front, and only then does the app get its link. So the right to come to the front is given away while it is still ours.
        const int anyProcess = -1;
        Program.AllowSetForegroundWindow(anyProcess);
        DialogResult = Chosen is not null;
    }
}
