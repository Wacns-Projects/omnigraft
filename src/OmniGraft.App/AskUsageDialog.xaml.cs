using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One program that can ask, with the text to give it and what came of copying it.</summary>
internal sealed class AskUsagePlace(string name, bool isLine, string help, string text, string after) : Observable
{
    private string answer = "";
    public string Name => name;
    public string Help => help;
    public string Text => text;
    public string After => after;
    public string Spoken => isLine ? Phrase.Of($"The line for {name}") : Phrase.Of($"The text for {name}");
    public string CopySpoken => isLine ? Phrase.Of($"Copy the line for {name}") : Phrase.Of($"Copy the text for {name}");
    public string Answer { get => answer; set => Set(ref answer, value); }
}

/// <summary>Shows how Claude or Codex gets to look up the usage here, and what it then sends. OmniGraft changes no settings for it: the person copies the lines.</summary>
internal partial class AskUsageDialog : Window
{
    /// Replaced by tests, which must leave the clipboard alone.
    internal Action<string> Copy { get; set; } = Clipboard.SetText;
    internal Action<UIElement> Announce { get; set; } = MainWindow.Announce;

    /// <param name="program">The full path of omnigraft.exe.</param>
    /// <param name="names">The names that are sent, a line for each app.</param>
    public AskUsageDialog(string program, string names, IReadOnlyList<KeyValuePair<string, string>> variables)
    {
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(580 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Intro.Text = Phrase.Of("Once you have added it, you can ask, for example, which account has the most left, or what this week would cost through the API.") + " " + McpSetup.Reads;
        (Sent.Text, What.Text, NamesHead.Text, Names.Text, Update.Text) = (McpSetup.Sent, McpSetup.What, McpSetup.Names, names, McpSetup.AfterUpdate);
        var help = Phrase.Of("Paste this line into PowerShell. For another account, first choose “Open terminal as this account” in its menu.");
        Places.ItemsSource = new AskUsagePlace[]
        {
            new("Claude Code", true, help, McpSetup.ClaudeCode(program, variables), TakeOut(McpSetup.WithoutClaudeCode)),
            new(Phrase.Of("Claude app"), false, Phrase.Of("In the Claude app, choose Settings, Developer and Edit Config, and put this into the file. If it has “mcpServers” already, add only the part “omnigraft” there."),
                McpSetup.ClaudeApp(program, variables), Phrase.Of("Then quit the Claude app, also by the clock, and open it again. To take it out, delete the part “omnigraft”. Each account’s app has a file of its own.")),
            new("Codex", true, help, McpSetup.Codex(program, variables), TakeOut(McpSetup.WithoutCodex)),
        };
        Note.Text = Phrase.Of("OmniGraft doesn’t change the settings of Claude or Codex for this. Take it out there before you remove OmniGraft.");
        Loaded += (_, _) => CloseButton.Focus();
    }

    /// Where the switch is kept. Without it, only reading is explained.
    public MainModel? Model
    {
        get;
        init
        {
            field = value;
            ControlPart.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
            ControlSwitch.IsChecked = ChangeSwitch.IsEnabled = value?.ControlByPrograms == true;
            ChangeSwitch.IsChecked = value?.ChangesByPrograms == true;
            MemorySwitch.IsChecked = value?.MemoryForPrograms == true;
        }
    }

    private void ControlClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var on = ControlSwitch.IsChecked == true && RiskDialog.Accepts(this, model, Risk.Control);
        ControlSwitch.IsChecked = ChangeSwitch.IsEnabled = model.ControlByPrograms = on;
        if (!on) { ChangeSwitch.IsChecked = model.ChangesByPrograms = false; ChangeText.Text = ""; }
        ControlText.Text = on ? Phrase.Of("On. In Claude Code, open /mcp and choose Reconnect. Open other apps again.") : Phrase.Of("Off. They can only read.");
    }

    private void ChangeClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var on = ChangeSwitch.IsChecked == true && RiskDialog.Accepts(this, model, Risk.Change);
        ChangeSwitch.IsChecked = model.ChangesByPrograms = on;
        ChangeText.Text = on ? Phrase.Of("On. An agent that is asked can change files when the task needs it.") : Phrase.Of("Off. An agent that is asked only reads.");
    }

    private void MemoryClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var on = MemorySwitch.IsChecked == true && RiskDialog.Accepts(this, model, Risk.Memory);
        MemorySwitch.IsChecked = model.MemoryForPrograms = on;
        MemoryText.Text = on ? Phrase.Of("On. In Claude Code, open /mcp and choose Reconnect. Open other apps again.") : Phrase.Of("Off. They can’t read your conversations.");
    }

    private static string TakeOut(string command) => Phrase.Of($"To take it out: {command}");

    private void CopyText(object sender, RoutedEventArgs e)
    {
        var place = (AskUsagePlace)((FrameworkElement)sender).DataContext;
        // The same answer as the last time wouldn't be read out again.
        foreach (var each in (IEnumerable<AskUsagePlace>)Places.ItemsSource) each.Answer = "";
        try { Copy(place.Text); place.Answer = Phrase.Of("Copied."); }
        catch (ExternalException) { place.Answer = Phrase.Of("Another program is using the clipboard. Try again."); }
    }

    private void AnswerChanged(object? sender, DataTransferEventArgs e)
    {
        // It has to be on screen before it can be read out.
        if (sender is TextBlock { Text.Length: > 0 } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { text.BringIntoView(); Announce(text); });
    }
}
