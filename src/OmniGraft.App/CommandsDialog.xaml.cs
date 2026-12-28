using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One copy of a command, with what can be done about it.</summary>
internal sealed class CopyLine(CommandCopy copy, bool isOneOfSeveral) : Observable
{
    private string answer = "", removeAnswer = "";
    private bool isFree = true;

    public CommandCopy Copy => copy;
    public string File => copy.File;
    private string Name => Apps.CliName(copy.App);
    public string About => string.Join(" · ", new[]
    {
        copy.Version is { } version ? Phrase.Of($"Version {version}") : Phrase.Of("Version not known"),
        copy.Source switch
        {
            CommandSource.Maker => Phrase.Of($"Installed with {Commands.Maker(copy.App)}’s installer"),
            CommandSource.Npm => Phrase.Of("Installed with npm"),
            CommandSource.WinGet => Phrase.Of("Installed with WinGet"),
            CommandSource.App when copy.App == Provider.ChatGpt => Phrase.Of("Part of the ChatGPT app, which updates it"),
            CommandSource.App => Phrase.Of("Part of an app from the Microsoft Store, which updates it"),
            _ => Phrase.Of("OmniGraft can’t tell how it was installed. Update it the same way"),
        },
        copy.WindowsUses ? Phrase.Of("Windows uses this one") : copy.IsOnPath ? Phrase.Of("Windows finds another one first") : Phrase.Of("A terminal doesn’t find it by its name"),
        // Only worth saying when it isn't the same one.
        copy is { OmniGraftUses: true, WindowsUses: false } ? Phrase.Of("OmniGraft uses this one") : "",
    }.Where(t => t.Length > 0));

    public bool CanBeUpdated => copy.UpdateLine is not null;
    public bool IsFree { get => isFree; set => Set(ref isFree, value); }
    public string UpdateSpoken => Phrase.Of($"Update {Name} in {copy.File}");
    /// What came of the button, beside it.
    public string Answer { get => answer; set => Set(ref answer, value); }

    /// A copy inside an app goes with the app, and is no reason to remove anything.
    public bool IsOneOfSeveral => isOneOfSeveral && copy.Source != CommandSource.App;
    public string RemoveSpoken => Phrase.Of($"How to remove {copy.File}");
    public string? RemoveLine => copy.RemoveLine;
    public string RemoveText => (copy.RemoveLine, copy.Source) switch
    {
        (null, CommandSource.Maker) => Phrase.Of($"{Commands.Maker(copy.App)} doesn’t say how to remove this copy."),
        (null, _) => Phrase.Of("Remove it the way it was installed. OmniGraft can’t tell which way that was."),
        _ => Phrase.Of($"Close every session of {Name}, then run this in PowerShell. Your settings and conversations stay."),
    };
    public string CopyRemoveSpoken => Phrase.Of($"Copy the command that removes {copy.File}");
    public string RemoveAnswer { get => removeAnswer; set => Set(ref removeAnswer, value); }
}

/// <summary>One command with its copies, or how to get it.</summary>
internal sealed class CommandPart(Provider app, bool hasOther = false) : Observable
{
    private string answer = "", note = "";
    private IReadOnlyList<CopyLine>? copies;

    public Provider App => app;
    public string Name => Apps.CliName(app);
    public string Title => $"{Apps.ProgramName(app)} ({Name})";
    public string? Problem { get; private set; }
    public IReadOnlyList<CopyLine> Copies => copies ?? [];
    public bool IsMissing => copies is { Count: 0 } && Problem is null;
    public string State => Problem ?? (copies is null ? Phrase.Of("Looking…") : copies.Count == 0 ? NotHere : copies.Count(c => c.IsOneOfSeveral) is > 1 and var count
        ? string.Join(" ", Phrase.Count(count, $"1 copy is installed.", $"{Numbers.Count(count):count} copies are installed."), Phrase.Of("Updating one leaves the others as they are."),
            Phrase.Of(copies.Any(c => c.Copy.WindowsUses) ? "Windows uses the first one, unless a terminal was set up otherwise." : "Windows finds none of them by its name."), Phrase.Of("It is simpler to keep only one."))
        : "");
    private string NotHere => AppParts.HasDesktop(app) ? Phrase.Of("Not installed.")
        : hasOther ? Phrase.Of($"The command wasn’t found. The {Providers.Label(app)} app for Windows is another program, which OmniGraft can’t open as an account yet.")
        : Phrase.Of("The command wasn’t found.");
    public string Summary => Problem is not null ? Phrase.Of($"{Name}: couldn’t be looked for.")
        : Copies.Count == 0 ? AppParts.HasDesktop(app) ? Phrase.Of($"{Name}: not installed.") : Phrase.Of($"{Name}: command not found.")
        : Copies.Count(c => c.IsOneOfSeveral) is > 1 and var count ? Phrase.Count(count, $"{Name}: 1 copy.", $"{Name}: {Numbers.Count(count):count} copies.") : Phrase.Of($"{Name}: installed.");
    /// About an update of a copy that isn't in the list.
    public string Note { get => note; set => Set(ref note, value); }
    public string InstallText => Phrase.Of($"This is {Commands.Maker(app)}’s own command. Paste it into PowerShell. It downloads {Name} and installs it.");
    public string InstallLine => Commands.InstallLine(app);
    public string InstallSpoken => Phrase.Of($"Command that installs {Name}");
    public string CopyInstallSpoken => Phrase.Of($"Copy the command that installs {Name}");
    public string PageSpoken => Phrase.Of($"Open {Commands.Maker(app)}’s page about {Name}");
    public string Answer { get => answer; set => Set(ref answer, value); }

    public void Show(IReadOnlyList<CommandCopy> found)
    {
        var several = found.Count(c => c.Source != CommandSource.App) > 1;
        (copies, Problem) = (found.Select(c => new CopyLine(c, several)).ToList(), null);
        Changed("");
    }
    public void Fail(string problem) { Problem = problem; Changed(""); }
}

/// <summary>Shows where the commands of the apps are installed, and starts the makers' own updates when the person asks for one.</summary>
internal partial class CommandsDialog : Window
{
    private readonly MainModel model;
    private readonly List<CommandPart> parts;
    private bool isClosed;

    /// Replaced by tests, which can't answer a dialog, and must leave the clipboard and the browser alone.
    internal Func<string, bool> Confirm { get; set; }
    internal Action<string> Copy { get; set; } = Clipboard.SetText;
    internal Action<string> OpenPage { get; set; } = News.OpenPage;
    internal Action<UIElement> Announce { get; set; } = MainWindow.Announce;

    /// <param name="first">The one that somebody came for.</param>
    public CommandsDialog(MainModel model, Provider? first = null)
    {
        this.model = model;
        parts = [.. Enum.GetValues<Provider>().OrderBy(p => p != first).Select(p => new CommandPart(p, model.Groups.Any(g => g.Provider == p && g.HasOther)))];
        if (model.Scene is not null) OpenPage = _ => throw new Core.GraftException(Phrase.Of("The demo opens no browser."));
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(580 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Confirm = text => QuestionBox.Asks(this, text, Title, MessageBoxImage.Question);
        List.ItemsSource = parts;
        Closed += (_, _) => isClosed = true;
        Loaded += async (_, _) =>
        {
            CloseButton.Focus();
            await Task.WhenAll(parts.Select(FirstLookAsync));
            if (isClosed) return;
            Summarize();
            Announce(Summary);
        };
    }

    private void Summarize() => Summary.Text = string.Join(" ", parts.Select(p => p.Summary));

    private async Task FirstLookAsync(CommandPart part)
    {
        // Asked first: one that ends while this looks still has to be answered.
        var running = model.CommandUpdate(part.App);
        await LookAsync(part);
        if (running is { } its && !isClosed) Follow(part, its.Copy, its.Ended, false);
    }

    private async Task LookAsync(CommandPart part)
    {
        try { part.Show(await model.FindCommandsAsync(part.App)); }
        catch (Exception e) { part.Fail(Problem.Describe(e, Phrase.Of($"OmniGraft couldn’t look for {part.Name}."))); }
    }

    internal static string Question(CommandCopy copy)
    {
        var name = Apps.CliName(copy.App);
        var installs = copy.Source switch
        {
            CommandSource.Npm => Phrase.Of("npm then downloads and installs the newest version."),
            CommandSource.WinGet => Phrase.Of("WinGet then downloads and installs the newest version."),
            _ => Phrase.Of($"{Commands.Maker(copy.App)}’s own updater then downloads and installs the newest version."),
        };
        var first = copy.App is Provider.Kimi or Provider.Grok ? Phrase.Of($"While a session of {name} is open, it isn’t started.") : Phrase.Of($"Close open sessions of {name} first, or the update may fail.");
        return $"{Phrase.Of($"Update {name}?")}\n\n{Phrase.Of("A terminal opens and runs this:")}\n\n{copy.UpdateLine}\n\n{installs} {first}";
    }

    private void Update(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var line = (CopyLine)button.DataContext;
        var hadKeyboard = FocusManager.GetFocusedElement(this) == button;
        if (!line.IsFree || !Confirm(Question(line.Copy))) return;
        Follow(parts.First(p => p.App == line.Copy.App), line.Copy, model.UpdateCommandAsync(line.Copy), hadKeyboard);
    }

    /// Shows an update that runs, and what came of it.
    private async void Follow(CommandPart part, CommandCopy copy, Task<string> ended, bool hadKeyboard)
    {
        void Say(string text)
        {
            // A new line has no parts until it is laid out, and a text that it begins with isn't read out.
            UpdateLayout();
            // The list is made anew by each look, and the copy may be gone from it.
            if (part.Copies.FirstOrDefault(c => Files.Same(c.File, copy.File)) is { } line) (line.Answer, part.Note) = (text, "");
            else part.Note = text;
        }
        foreach (var each in part.Copies) each.IsFree = false;
        Say(Phrase.Of("Running in a terminal. Close it when it is done."));
        var problem = await ended;
        if (isClosed) return;
        if (problem.Length == 0)
        {
            await LookAsync(part);
            if (isClosed) return;
            Summarize();
        }
        foreach (var each in part.Copies) each.IsFree = true;
        var now = part.Copies.FirstOrDefault(c => Files.Same(c.File, copy.File));
        Say(problem.Length > 0 ? problem : now is null ? Phrase.Of("The copy that was updated isn’t there any more.") : (copy.Version, now.Copy.Version) switch
        {
            ({ } old, { } its) when old != its => Phrase.Of($"Updated from {old} to {its}."),
            // Its own updater only downloads. Kimi changes itself at the next start.
            ({ } old, { }) when copy is { App: Provider.Kimi, Source: CommandSource.Maker } => Phrase.Of($"Still version {old}. If Kimi Code downloaded a newer one, it is put in place the next time kimi starts."),
            ({ } old, { }) => Phrase.Of($"Still version {old}. It is the newest, or the update failed."),
            _ => Phrase.Of("The terminal was closed. OmniGraft can’t tell whether the version changed."),
        });
        if (hadKeyboard) FindPlace(now);
    }

    /// The button was off, and may be another one now, which would leave the keyboard nowhere.
    private void FindPlace(CopyLine? line)
    {
        // Whoever went elsewhere meanwhile stays there.
        if (FocusManager.GetFocusedElement(this) is UIElement { IsVisible: true, IsEnabled: true } held && held != this && (held as FrameworkElement)?.DataContext != line) return;
        var place = ChatWindow.Parts<Button>(List).FirstOrDefault(b => b.Name == "UpdateButton" && b.DataContext == line) ?? CloseButton;
        // Taking the keyboard would bring this window in front of the one in use. It is found there when the person comes back.
        if (IsActive) place.Focus();
        else FocusManager.SetFocusedElement(this, place);
    }

    private void CopyRemoveLine(object sender, RoutedEventArgs e)
    {
        var line = (CopyLine)((FrameworkElement)sender).DataContext;
        line.RemoveAnswer = Copied(line.RemoveLine!);
    }

    private void CopyInstallLine(object sender, RoutedEventArgs e)
    {
        var part = (CommandPart)((FrameworkElement)sender).DataContext;
        part.Answer = Copied(part.InstallLine);
    }

    private string Copied(string text)
    {
        try { Copy(text); return Phrase.Of("Copied."); }
        catch (ExternalException) { return Phrase.Of("Another program is using the clipboard. Try again."); }
    }

    private void ShowPage(object sender, RoutedEventArgs e)
    {
        var part = (CommandPart)((FrameworkElement)sender).DataContext;
        try { OpenPage(Commands.Page(part.App)); part.Answer = ""; }
        catch (Exception x) { part.Answer = Problem.Describe(x, Phrase.Of("The page couldn’t be opened.")); }
    }

    private void AnswerChanged(object? sender, DataTransferEventArgs e)
    {
        // It has to be on screen before it can be read out.
        if (sender is TextBlock { Text.Length: > 0 } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { text.BringIntoView(); Announce(text); });
    }
}
