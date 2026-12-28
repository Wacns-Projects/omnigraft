using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A text to copy, with what came of it.</summary>
/// <param name="spoken">What it is, for a screen reader, and what the button beside it does.</param>
internal sealed class StatusLineBlock(string when, string text, string spoken, string copySpoken) : Observable
{
    private string answer = "";
    public string When => when;
    public string Text => text;
    public string Spoken => spoken;
    public string CopySpoken => copySpoken;

    /// <param name="isFirst">The first of two is for what was found on this PC.</param>
    public static StatusLineBlock Of(StatusLineText its, bool isFirst)
    {
        if (its.Shell == StatusLineShell.Any) return new("", its.Text, Phrase.Of("The lines for the settings"), Phrase.Of("Copy the lines for the settings"));
        var (when, within) = (its.Shell, isFirst) switch
        {
            (StatusLineShell.PowerShell, true) => (Phrase.Of("Without Git for Windows (not found on this PC)"), Phrase.Of("without Git for Windows (not found on this PC)", "inside a sentence")),
            (StatusLineShell.PowerShell, false) => (Phrase.Of("Without Git for Windows"), Phrase.Of("without Git for Windows", "inside a sentence")),
            (_, true) => (Phrase.Of("With Git for Windows installed (found on this PC)"), Phrase.Of("with Git for Windows installed (found on this PC)", "inside a sentence")),
            _ => (Phrase.Of("With Git for Windows installed"), Phrase.Of("with Git for Windows installed", "inside a sentence")),
        };
        return new(when, its.Text, Phrase.Of($"The lines for the settings, {within}"), Phrase.Of($"Copy the lines for the settings, {within}"));
    }

    public string Answer { get => answer; set => Set(ref answer, value); }
}

/// <summary>Shows how an account gets its limits at the bottom of the terminal. OmniGraft changes no settings for it: the person copies the lines.</summary>
internal partial class StatusLineDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private StatusLineSetup? shown;
    private bool isClosed, isLooking, hasLooked;

    /// Replaced by tests, which must leave the clipboard alone.
    internal Action<string> Copy { get; set; } = Clipboard.SetText;
    internal Action<UIElement> Announce { get; set; } = MainWindow.Announce;

    public StatusLineDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = Phrase.Of($"Status line of {row.FullName}");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(580 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        // The steps come after it was put in the middle, and it grows downwards.
        SizeChanged += (_, _) => OnScreen.Keep(this);
        Closed += (_, _) => isClosed = true;
        if (row.Account.Provider == Provider.ChatGpt) { ShowCodex(); Loaded += (_, _) => CloseButton.Focus(); return; }
        Intro.Text = Phrase.Of($"{App} can show your limits, how long they last and what the session would cost through the API at the bottom of its terminal.");
        Loaded += async (_, _) => { CloseButton.Focus(); await LookAsync(); };
        // The person comes back from the editor.
        Activated += async (_, _) => { if (hasLooked) await LookAsync(); };
    }

    private string App => row.Account.Provider == Provider.Claude ? "Claude Code" : "agy";

    private static void Say(TextBlock part, string text) => (part.Text, part.Visibility) = (text, text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);

    internal async Task LookAsync()
    {
        if (isLooking) return;
        isLooking = true;
        try
        {
            var setup = await model.StatusLineOfAsync(row.Account);
            if (setup is null) throw new InvalidOperationException();
            if (isClosed || shown is { } old && old.State == setup.State && old.Blocked == setup.Blocked && old.Texts.SequenceEqual(setup.Texts)) return;
            Show(setup);
            Announce(State);
            if (More.Text.Length > 0) Announce(More);
        }
        catch (Exception e)
        {
            if (isClosed) return;
            // The next look has to show everything again.
            shown = null;
            State.Text = Problem.Describe(e, Phrase.Of("OmniGraft couldn’t look at the settings."));
            Say(More, "");
            Announce(State);
        }
        finally { (isLooking, hasLooked) = (false, true); }
    }

    private void Show(StatusLineSetup setup)
    {
        shown = setup;
        // The boxes with the lines are made anew, and a part may go.
        var held = FocusManager.GetFocusedElement(this) as DependencyObject;
        var heldInParts = held is Visual its && (TextPart.IsAncestorOf(its) || FilePart.IsAncestorOf(its));
        var isDone = setup.State == StatusLineState.Ours;
        var isPossible = setup.Texts.Count > 0;
        Example.Text = setup.Example;
        ExamplePart.Visibility = Visibility.Visible;
        State.Text = !isPossible && !isDone ? Phrase.Of("Not possible while OmniGraft is in a folder of the network with a space or an unusual sign in its path. The shell that agy uses can’t go there.") : setup.State switch
        {
            StatusLineState.Ours => Phrase.Of("It is set up for this account."),
            StatusLineState.Moved => Phrase.Of("This account has OmniGraft’s status line, but not the one of this OmniGraft."),
            StatusLineState.Other => Phrase.Of("This account has another status line. There can be only one."),
            StatusLineState.Unreadable => Phrase.Of("OmniGraft can’t read this account’s settings, so look yourself whether “statusLine” is there already."),
            _ => Phrase.Of("Not set up for this account yet."),
        };
        Say(More, string.Join(" ", new[]
        {
            setup.State == StatusLineState.Other ? Phrase.Of("If you want to go back to it later, keep a copy of its lines.") : "",
            isDone && setup.Texts.Count > 1 ? Phrase.Of("If the line stays empty, try the other lines below.") : "", setup.Blocked ?? "",
        }.Where(t => t.Length > 0)));

        FilePart.Visibility = isPossible || isDone ? Visibility.Visible : Visibility.Collapsed;
        FileHeading.Text = isDone ? Phrase.Of("Where it is") : Phrase.Of("1. Open the settings file");
        Say(FileHelp, isDone ? Phrase.Of("To take it out, delete “statusLine” with all its lines from this file. Do that before you remove OmniGraft.") : setup.State == StatusLineState.NoFile
            ? Phrase.Of("It isn’t there yet. Make a text file with this name in this folder. It must end in .json, not in .txt.") : Phrase.Of("Notepad or any other text editor will do."));
        FileBox.Text = setup.File;

        TextPart.Visibility = isPossible && (!isDone || setup.Texts.Count > 1) ? Visibility.Visible : Visibility.Collapsed;
        TextHeading.Text = isDone ? Phrase.Of("The lines") : Phrase.Of("2. Paste these lines");
        TextHelp.Text = (setup.State switch
        {
            StatusLineState.NoFile => Phrase.Of("They are the whole file."),
            StatusLineState.Blank => Phrase.Of("They replace everything in the file, which has no settings yet."),
            StatusLineState.None => Phrase.Of("They go right after the first { of the file. Keep the comma at the end."),
            StatusLineState.Unreadable => Phrase.Of("They go between the first { and the last } of the file. Put a comma between them and what is before or after. If “statusLine” is there already, replace it and everything up to the } that closes it."),
            _ => Phrase.Of("They replace “statusLine” and everything up to the } that closes it. Leave a comma after it as it is."),
        }) + (setup.Texts.Count > 1 ? " " + Phrase.Of("Claude Code uses another shell when Git for Windows is installed, so copy only those that fit this PC.") : "");
        Texts.ItemsSource = setup.Texts.Select((t, i) => StatusLineBlock.Of(t, isFirst: i == 0)).ToList();

        LastPart.Visibility = isPossible && !isDone ? Visibility.Visible : Visibility.Collapsed;
        LastHeading.Text = Phrase.Of("3. Save the file");
        LastHelp.Text = setup.App == Provider.Claude ? Phrase.Of("Claude Code shows the line by itself, in folders that you told it to trust. The limits are there after its first answer.") : Phrase.Of("If the line doesn’t come, start agy again.");
        Say(Note, isPossible && !isDone ? Phrase.Of("OmniGraft only looks at this file and never changes it for this. Before you remove OmniGraft, take the lines out again.") : "");
        if (!heldInParts) return;
        UpdateLayout();
        if (FocusManager.GetFocusedElement(this) is not UIElement { IsVisible: true } now || now == this) FocusManager.SetFocusedElement(this, CloseButton);
    }

    /// https://learn.chatgpt.com/docs/developer-commands?surface=cli
    private void ShowCodex()
    {
        Intro.Text = Phrase.Of("Codex can’t show OmniGraft’s line. By OpenAI’s documentation, its status line has only parts of its own, and no way to run another program.");
        State.Text = Phrase.Of("It can show its own rate limits there.");
        TextPart.Visibility = LastPart.Visibility = Visibility.Visible;
        TextHeading.Text = Phrase.Of("1. Type this in Codex");
        TextHelp.Text = Phrase.Of("Open a terminal as this account and start codex first.");
        Texts.ItemsSource = new[] { new StatusLineBlock("", "/statusline", Phrase.Of("The command for Codex"), Phrase.Of("Copy the command for Codex")) };
        LastHeading.Text = Phrase.Of("2. Choose the rate limits");
        LastHelp.Text = Phrase.Of("Turn them on in the list and confirm. Codex saves your choice itself.");
        // The keyboard starts there, and a screen reader reads only that.
        AutomationProperties.SetHelpText(CloseButton, $"{Intro.Text} {State.Text}");
    }

    private string Copied(string text)
    {
        try { Copy(text); return Phrase.Of("Copied."); }
        catch (ExternalException) { return Phrase.Of("Another program is using the clipboard. Try again."); }
    }

    private void CopyText(object sender, RoutedEventArgs e)
    {
        var block = (StatusLineBlock)((FrameworkElement)sender).DataContext;
        // The same answer as the last time wouldn't be read out again.
        foreach (var each in (IEnumerable<StatusLineBlock>)Texts.ItemsSource) each.Answer = "";
        block.Answer = Copied(block.Text);
    }

    private void CopyFile(object sender, RoutedEventArgs e) => AnswerFile(Copied(FileBox.Text));

    private async void ShowFile(object sender, RoutedEventArgs e)
    {
        FileAnswer.Text = "";
        try { await model.ShowStatusLineFileAsync(row.Account); }
        catch (Exception x) { AnswerFile(Problem.Describe(x, Phrase.Of("The folder couldn’t be opened."))); }
    }

    private void AnswerFile(string text)
    {
        FileAnswer.Text = text;
        Announce(FileAnswer);
    }

    private void AnswerChanged(object? sender, DataTransferEventArgs e)
    {
        // It has to be on screen before it can be read out.
        if (sender is TextBlock { Text.Length: > 0 } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { text.BringIntoView(); Announce(text); });
    }
}
