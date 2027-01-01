using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What a person has to accept once before it can be used.
internal enum Risk { Unattended, Control, Memory, Phone, Chat, Change }

/// <summary>Says what can go wrong before something risky is turned on for the first time, and how to undo it. Nothing is turned on without the tick.</summary>
internal partial class RiskDialog : Window
{
    private RiskDialog(Window? owner, Risk risk)
    {
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(500 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        (Heading.Text, List.ItemsSource, Undo.Text) = Of(risk);
    }

    internal static (string Heading, IReadOnlyList<string> Points, string Undo) Of(Risk risk) => risk switch
    {
        Risk.Unattended => (Phrase.Of("An agent will work without you"),
            [Phrase.Of("It uses the limits of the account, or your credits, while you aren’t there to stop it."),
             Phrase.Of("What it reads can hold instructions from others. If you allow changes, it can then change or delete files in the folder. Keep a copy or use Git there."),
             Phrase.Of("The makers of the apps can have rules about automated use. Plan real work, not messages that only start a limit window.")],
            Phrase.Of("To undo it, turn the task off or remove it. What an agent changed stays changed.")),
        Risk.Control => (Phrase.Of("Other programs will control OmniGraft"),
            [Phrase.Of("An assistant or program that you connect can open and close accounts, change which one you prefer, and give an account a prompt that uses its limits."),
             Phrase.Of("It then learns the names of your accounts, as you see them in OmniGraft."),
             Phrase.Of("An assistant can be misled by what it reads, so connect only one that asks you before it uses a tool.")],
            Phrase.Of("To undo it, turn the switch off. It counts at once, also for what is connected.")),
        Risk.Memory => (Phrase.Of("Other programs will read your past conversations"),
            [Phrase.Of("An assistant that you connect can search what you and all your assistants wrote on this PC, in every account, and sends what it reads to its maker."),
             Phrase.Of("Keys and passwords of known kinds are hidden, but not everything private looks like one. Conversations that you hide in OmniGraft are left out."),
             Phrase.Of("An assistant can be misled by what it reads, also to search for something else. Connect only one that asks you before it uses a tool.")],
            Phrase.Of("To undo it, turn the switch off. It counts at once. What an assistant has read already stays with its maker.")),
        Risk.Change => (Phrase.Of("Agents will change files for other agents"),
            [Phrase.Of("An assistant that you connect can give an agent of another account a task, and that agent then changes files in the folder without asking you."),
             Phrase.Of("What either of them reads can hold instructions from others, so a file or web page could bring them to change something else there. Keep a copy or use Git."),
             Phrase.Of("Your agents and board shows what was asked and what came of it.")],
            Phrase.Of("To undo it, turn the switch off. It counts at once. What was changed stays changed.")),
        Risk.Chat => (Phrase.Of("An agent will work for you in OmniGraft"),
            [Phrase.Of("The app’s own command does the work, with its own sign-in, and uses the limits of the account or your credits as in a terminal."),
             Phrase.Of("What you allow is done at once: files can be changed or deleted, and commands run. Read what it asks, and keep a copy or use Git in the folder."),
             Phrase.Of("The makers of the apps can have rules about using an account through another program. Look at them if it is an account of your company.")],
            Phrase.Of("To undo it, close the chat. What an agent changed stays changed.")),
        _ => (Phrase.Of("Your limits will be seen in your network"),
            [Phrase.Of("OmniGraft shows a small page to devices that you add, as long as it runs. Windows can ask whether to allow it in private networks."),
             Phrase.Of("The page isn’t encrypted, so somebody in the same network could read along. It holds only names of accounts, plans and limits, and can’t change anything."),
             Phrase.Of("Use it only at home, and not in a hotel or café.")],
            Phrase.Of("To undo it, turn the switch off or remove the device.")),
    };

    /// True when it was accepted before, or is now.
    public static bool Accepts(Window? owner, MainModel model, Risk risk)
    {
        if (model.HasAccepted(risk)) return true;
        if (!Ask(owner, risk)) return false;
        model.Accept(risk);
        return true;
    }

    /// Replaced by tests.
    internal static Func<Window?, Risk, bool> Ask { get; set; } = (owner, risk) => new RiskDialog(owner, risk).ShowDialog() == true;
    internal static RiskDialog Example(Window? owner, Risk risk) => new(owner, risk);

    private void Ticked(object sender, RoutedEventArgs e) => Accept.IsEnabled = Understood.IsChecked == true;
    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
