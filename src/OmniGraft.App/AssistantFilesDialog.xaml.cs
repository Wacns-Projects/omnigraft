using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows and saves the texts of OpenClaw and Hermes, one at a time.</summary>
internal partial class AssistantFilesDialog : Window
{
    private sealed record FolderChoice(AssistantFolder Its) { public override string ToString() => OtherAssistants.NameOf(Its.Of); }
    private sealed record FileChoice(AssistantFile Its) { public override string ToString() => $"{Its.Name} · {WhatIs(Its.Kind)}"; }

    private readonly MainModel model;
    private AssistantText? saved;
    private FolderChoice? folder;
    private FileChoice? file;
    private string? earlier;
    private bool isBusy, isSetting;
    private int reading;
    /// Ended once the last thing that was chosen is shown.
    internal Task Shown { get; private set; } = Task.CompletedTask;
    /// Replaced by tests, which can’t answer.
    internal Func<string, bool> Confirm { get; set; }

    public AssistantFilesDialog(Window? owner, MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Confirm = text => QuestionBox.Asks(this, text, Title);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 640);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= isBusy || HasChanges && (Covered.IsHiding(this) || !Confirm(LeaveQuestion));
        Loaded += (_, _) => CloseButton.Focus();
        Status.Text = Phrase.Of("Looking…");
        Shown = ListAsync();
    }

    /// For a picture, also of a file that the assistant changed meanwhile.
    internal static async Task<AssistantFilesDialog> At(string view, MainModel model)
    {
        var dialog = new AssistantFilesDialog(null, model);
        await dialog.Shown;
        if (view == "assistant-files") return dialog;
        dialog.AssistantBox.SelectedIndex = 1;
        await dialog.Shown;
        if (view == "assistant-files-hermes") return dialog;
        dialog.Words.Text += "\n§\nInvoices are due after 14 days.";
        await model.SaveAssistantFileAsync(dialog.file!.Its, "Tests run on GitHub.", dialog.saved!.Hash);
        await dialog.SaveAsync();
        // Nothing is asked when the picture is taken.
        dialog.Confirm = _ => true;
        return dialog;
    }

    private static string WhatIs(AssistantFileKind kind) => kind switch
    {
        AssistantFileKind.Work => Phrase.Of("how it works"), AssistantFileKind.Character => Phrase.Of("its character"), AssistantFileKind.Person => Phrase.Of("what it knows about you"), AssistantFileKind.Look => Phrase.Of("its name and look"),
        AssistantFileKind.Memory => Phrase.Of("what it keeps in mind"), AssistantFileKind.Day => Phrase.Of("notes of a day"), _ => Phrase.Of("a skill"),
    };

    private static string LeaveQuestion => Phrase.Of("Your changes to this text aren’t saved. Leave it without saving them?");
    private bool HasChanges => saved is not null && OtherAssistants.Plain(Words.Text) != OtherAssistants.Plain(saved.Text);

    private async Task ListAsync()
    {
        IReadOnlyList<AssistantFolder> all;
        try { all = await model.AssistantFoldersAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(Problem.Describe(e, Phrase.Of("The files couldn’t be looked for."))); return; }
        if (all.Count == 0) { Say(Phrase.Of("No folder of OpenClaw or Hermes is here any more.")); return; }
        Set(() => { AssistantBox.ItemsSource = all.Select(f => new FolderChoice(f)).ToList(); AssistantBox.SelectedIndex = 0; });
        AssistantPart.Visibility = Visibility.Visible;
        await TakeFolderAsync();
    }

    /// Choices that are made here and not by the person.
    private void Set(Action change) { isSetting = true; try { change(); } finally { isSetting = false; } }

    private void AssistantChosen(object sender, SelectionChangedEventArgs e)
    {
        if (isSetting) return;
        if (MayLeave()) Shown = TakeFolderAsync(); else Set(() => AssistantBox.SelectedItem = folder);
    }

    private void FileChosen(object sender, SelectionChangedEventArgs e)
    {
        if (isSetting) return;
        if (MayLeave()) Shown = TakeFileAsync(); else Set(() => FilesBox.SelectedItem = file);
    }

    private bool MayLeave() => !HasChanges || Confirm(LeaveQuestion);

    private Task TakeFolderAsync()
    {
        folder = (FolderChoice)AssistantBox.SelectedItem;
        Set(() => { FilesBox.ItemsSource = folder.Its.Files.Select(f => new FileChoice(f)).ToList(); FilesBox.SelectedIndex = folder.Its.Files.Count > 0 ? 0 : -1; });
        return TakeFileAsync();
    }

    private async Task TakeFileAsync()
    {
        var mine = ++reading;
        (file, saved, earlier) = (FilesBox.SelectedItem as FileChoice, null, null);
        Set(() => Words.Text = "");
        FilePart.Visibility = file is null ? Visibility.Collapsed : Visibility.Visible;
        NowPart.Visibility = Visibility.Collapsed;
        Refresh();
        if (file is null) { Say(folder!.Its.Problem is { } problem ? HiddenNames.Said(problem, Phrase.Of("Its files couldn’t be looked for.")) : Phrase.Of("It has none of these files yet. It makes them itself.")); return; }
        try
        {
            var (its, before) = await model.ReadAssistantFileAsync(file.Its);
            if (mine != reading) return;
            Show(its, before);
            Status.Text = "";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (mine == reading) Say(Problem.Describe(e, Phrase.Of("The file couldn’t be read."))); }
    }

    private void Show(AssistantText its, string? before)
    {
        (saved, earlier) = (its, before);
        Set(() => Words.Text = its.Text);
        NowPart.Visibility = Visibility.Collapsed;
        Refresh();
    }

    private void Typed(object sender, TextChangedEventArgs e)
    {
        if (isSetting) return;
        // The answer to the last saving is over, but not what to do about another text.
        if (NowPart.Visibility != Visibility.Visible) Status.Text = "";
        Refresh();
    }

    private void Refresh()
    {
        Accept.IsEnabled = !isBusy && HasChanges;
        // The style of this button would show the line under the letter as a sign.
        var word = NowPart.Visibility == Visibility.Visible ? Phrase.Of("_Save mine over it") : Phrase.Of("_Save");
        if ((Accept.Content as System.Windows.Controls.AccessText)?.Text != word) Accept.Content = new System.Windows.Controls.AccessText { Text = word };
        System.Windows.Automation.AutomationProperties.SetName(Accept, word.Replace("_", ""));
        Words.IsReadOnly = isBusy || saved is null;
        AssistantBox.IsEnabled = FilesBox.IsEnabled = EarlierButton.IsEnabled = !isBusy;
        EarlierButton.Visibility = earlier is not null && OtherAssistants.Plain(earlier) != OtherAssistants.Plain(Words.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (file is not { Its: var its }) return;
        var letters = its.Most > 0 ? OtherAssistants.Letters(Words.Text) : 0;
        CountText.Text = its.Most == 0 || saved is null ? "" : letters <= its.Most ? Phrase.Of($"{Numbers.Count(letters)} of {Numbers.Count(its.Most)} letters")
            : Phrase.Of($"{Numbers.Count(letters)} of {Numbers.Count(its.Most)} letters, which is too long for Hermes unless you raised its limit");
        NoteText.Text = its.Most > 0 ? Phrase.Of("A line with only § stands between two entries. An open chat is told of a change with its next message, and a new one begins with it.")
            : its.Of == OtherAssistant.Hermes ? Phrase.Of("A change counts from the next new chat.") : Phrase.Of("A change counts from its next message.");
    }

    private void ShowEarlier(object sender, RoutedEventArgs e)
    {
        if (earlier is null || !MayLeave()) return;
        Words.Text = earlier;
        Say(Phrase.Of("This is the text from before it was last saved here. It counts once you save it."));
        Words.Focus();
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveAsync();
    internal async Task SaveAsync()
    {
        if (isBusy || !HasChanges || file is null) return;
        isBusy = true;
        Refresh();
        try
        {
            var (its, before) = await model.SaveAssistantFileAsync(file.Its, Words.Text, saved!.Hash);
            isBusy = false;
            Show(its, before);
            Say(Phrase.Of("Saved."));
            CloseButton.Focus();
        }
        catch (AssistantFileChangedException e)
        {
            // From here on, saving is about the text that stands below.
            (isBusy, saved, NowBox.Text, NowPart.Visibility) = (false, e.Now, e.Now.Text, Visibility.Visible);
            Refresh();
            Say($"{e.Message} {Phrase.Of("What it holds now stands below yours. Take over what you want to keep, then save yours over it.")}");
            NowBox.Focus();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { isBusy = false; Refresh(); Say(Problem.Describe(e, Phrase.Of("The file couldn’t be saved."))); Accept.Focus(); }
    }

    private void Say(string text) { Status.Text = text; MainWindow.Announce(Status); }
}
