using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What a person has to accept once before it can be used.
internal enum Risk { Unattended, Control, Phone }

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
