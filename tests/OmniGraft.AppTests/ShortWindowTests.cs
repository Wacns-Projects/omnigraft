using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private static async Task<ShortDialog> ShowShort(MainModel model, AccountRow row)
    {
        var dialog = new ShortDialog(null, model, row);
        await Show(dialog);
        await Soon(dialog, () => dialog.Parts.IsEnabled);
        return dialog;
    }

    [Fact]
    public void The_short_command_is_made_only_on_save_and_the_PATH_only_after_its_own_button() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        var dialog = await ShowShort(model, row);
        Assert.Equal("claude-" + row.Account.Name, dialog.WordBox.Text);
        Assert.Empty(backend.Shorts);
        Assert.False(dialog.PathLine.IsVisible || dialog.RemoveButton.IsVisible || dialog.WordText.IsVisible);
        backend.ShortProblem = new GraftException("There is a command called that already.");
        await dialog.SaveAsync();
        Assert.Equal((true, "There is a command called that already."), (dialog.WordText.IsVisible, dialog.WordText.Text));
        backend.ShortProblem = null;
        dialog.WordBox.Text = "my-word";
        await dialog.SaveAsync();
        dialog.UpdateLayout();
        Assert.Equal("my-word", backend.Shorts[row.Account.Name]);
        Assert.Contains("don’t find it yet", dialog.WordText.Text);
        // The question names the folder, and nothing happened yet.
        Assert.True(dialog.PathLine.IsVisible && dialog.PathButton.IsVisible);
        Assert.Equal(@"C:\made up\short-commands", dialog.FolderText.Text);
        Assert.False(backend.IsInPath);
        Assert.False(dialog.SaveButton.IsEnabled);
        await dialog.AddToPathAsync();
        dialog.UpdateLayout();
        Assert.True(backend.IsInPath);
        Assert.False(dialog.PathLine.IsVisible);
        Assert.Contains("every terminal you open from now on", dialog.WordText.Text);
        await dialog.RemoveAsync();
        dialog.UpdateLayout();
        Assert.Empty(backend.Shorts);
        Assert.Equal("Removed my-word.", dialog.WordText.Text);
        Assert.Equal(["", "my-word"], backend.ShortsShown);
        Assert.False(dialog.RemoveButton.IsVisible);
        dialog.Close();
    });

    /// As the keyboard does it, to what has the focus. Says whether the window let the key through.
    private static bool Press(ShortDialog dialog, Key key, bool isHeld = false)
    {
        var target = (UIElement)FocusManager.GetFocusedElement(dialog);
        KeyEventArgs Args(RoutedEvent what)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(dialog)!, 0, key) { RoutedEvent = what };
            typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(args, [isHeld]);
            Assert.Equal(isHeld, args.IsRepeat);
            return args;
        }
        var before = Args(Keyboard.PreviewKeyDownEvent);
        target.RaiseEvent(before);
        if (!before.Handled) target.RaiseEvent(Args(Keyboard.KeyDownEvent));
        return !before.Handled;
    }

    [Fact]
    public void Enter_pressed_twice_or_held_never_changes_the_PATH() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        var dialog = await ShowShort(model, row);
        var told = new List<string>();
        void Hear(string text) { if (text.Contains(@"C:\made up\short-commands")) lock (told) told.Add(text); }
        MainWindow.Told += Hear;
        try
        {
            Assert.Same(dialog.WordBox, FocusManager.GetFocusedElement(dialog));
            Press(dialog, Key.Enter);
            // The button is there first.
            await Soon(dialog, () => { lock (told) return dialog.PathButton.IsVisible && told.Count > 0; });
            // The question is read out, and the focus stays where Enter does nothing now.
            Assert.Contains("your PATH", Assert.Single(told));
            Assert.Same(dialog.WordBox, FocusManager.GetFocusedElement(dialog));
            Press(dialog, Key.Enter);
            await Settle(dialog);
            Assert.False(backend.IsInPath);
        }
        finally { MainWindow.Told -= Hear; }
        // Held from somewhere else.
        dialog.PathButton.Focus();
        Assert.False(Press(dialog, Key.Enter, isHeld: true));
        await Settle(dialog);
        Assert.False(backend.IsInPath);
        // This is the yes.
        Assert.True(Press(dialog, Key.Enter));
        await Soon(dialog, () => backend.IsInPath);
        dialog.Close();
    });

    [Fact]
    public void The_button_for_omnigraft_itself_does_nothing_twice() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        var dialog = await ShowShort(model, row);
        dialog.ItselfButton.Focus();
        Press(dialog, Key.Enter);
        await Soon(dialog, () => dialog.ItselfText.IsVisible);
        await Settle(dialog);
        Assert.True(backend.HasItself && backend.IsInPath);
        Assert.Same(dialog.ItselfText, FocusManager.GetFocusedElement(dialog));
        Press(dialog, Key.Enter);
        await Settle(dialog);
        Assert.Equal([true], backend.ItselfSet);
        dialog.ItselfButton.Focus();
        Assert.False(Press(dialog, Key.Enter, isHeld: true));
        // The last word takes the folder out of the PATH, and then the button would add it again.
        Press(dialog, Key.Enter);
        backend.IsInPath = false;
        await Soon(dialog, () => dialog.ItselfText.Text.StartsWith("Removed"));
        await Settle(dialog);
        Assert.Contains("PATH", (string)dialog.ItselfButton.Content);
        Press(dialog, Key.Enter);
        await Settle(dialog);
        Assert.Equal([true, false], backend.ItselfSet);
        Assert.False(backend.IsInPath);
        dialog.Close();
    });

    [Theory]
    [InlineData(Key.Enter, true, true, true)] [InlineData(Key.Enter, false, false, false)] [InlineData(Key.System, true, true, true)]
    // The letter of a button presses it, and in a text box it is typed.
    [InlineData(Key.O, true, false, true)] [InlineData(Key.O, true, true, false)] [InlineData(Key.Tab, true, false, false)] [InlineData(Key.Back, true, true, false)]
    public void Held_keys_press_no_button_and_still_type(Key key, bool isRepeat, bool isTyping, bool isIgnored) => Assert.Equal(isIgnored, ShortDialog.IsHeldPress(key, isRepeat, isTyping));

    [Fact]
    public void A_missing_file_of_omnigraft_is_made_again_and_never_called_working() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        (backend.HasItself, backend.IsInPath, backend.ItselfProblem, backend.IsMended) = (true, true, "The file is missing.", false);
        var dialog = await ShowShort(model, row);
        Assert.Equal(("Let terminals find omnigraft", "Add the word _omnigraft", "The file is missing."), (dialog.ItselfLine.Text, dialog.ItselfButton.Content, dialog.ItselfText.Text));
        Assert.DoesNotContain("works in every terminal", dialog.ItselfLine.Note);
        await dialog.SetItselfAsync();
        Assert.Equal("The file is missing.", dialog.ItselfText.Text);
        dialog.Close();
        (backend.IsInPath, backend.IsMended) = (false, true);
        dialog = await ShowShort(model, row);
        await dialog.SetItselfAsync();
        Assert.Equal([true, true], backend.ItselfSet);
        Assert.Equal((true, null, "Open a new terminal to use omnigraft."), (backend.IsInPath, backend.ItselfProblem, dialog.ItselfText.Text));
        dialog.Close();
    });

    [Fact]
    public void Another_omnigraft_that_comes_first_is_told_instead_of_that_it_works() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        const string file = @"C:\tools\omnigraft.exe";
        (backend.HasItself, backend.IsInPath, backend.ItselfProblem, backend.ItselfElsewhere) = (true, true, "Terminals start another omnigraft instead: " + file, file);
        var dialog = await ShowShort(model, row);
        Assert.Equal("Terminals find another omnigraft", dialog.ItselfLine.Text);
        Assert.Contains(file, dialog.ItselfText.Text);
        Assert.DoesNotContain("works in every terminal", dialog.ItselfLine.Note);
        // Adding it again would change nothing.
        Assert.Equal("Remove the word _omnigraft", dialog.ItselfButton.Content);
        dialog.ItselfButton.Focus();
        await dialog.SetItselfAsync();
        Assert.Equal([false], backend.ItselfSet);
        // The line is gone then, and the news stays in sight.
        Assert.Equal((false, true, "Removed the word omnigraft."), (dialog.ItselfLine.IsVisible, dialog.FolderNews.IsVisible, dialog.FolderNews.Text));
        Assert.Same(dialog.FolderNews, FocusManager.GetFocusedElement(dialog));
        dialog.Close();
    });

    /// OmniGraft's own helper runs from the folder of the command, for as long as sessions are looked at.
    [Fact]
    public void An_update_does_not_wait_for_the_helper_of_OmniGraft_itself()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft helper ");
        var file = Path.Combine(folder.FullName, "omnigraft.exe");
        // It only has to stay open, as the real one does.
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), file);
        using var helper = new ConsoleHelper(file);
        try
        {
            helper.Ask(1);
            Assert.True(Updates.InUse(folder.FullName));
            new Updates().StopIfInUse(folder.FullName, helper);
            Assert.False(Updates.InUse(folder.FullName));

            // Another one is somebody's.
            using var person = Process.Start(new ProcessStartInfo(file, "/d /q") { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
            try { Assert.Throws<StillRunsException>(() => new Updates().StopIfInUse(folder.FullName, helper)); }
            finally { person.Kill(); person.WaitForExit(); }
        }
        finally
        {
            helper.Dispose();
            for (var tries = 0; tries < 50 && Updates.InUse(folder.FullName); tries++) Thread.Sleep(100);
            folder.Delete(recursive: true);
        }
    }

    /// A program can be closed to these tests.
    private sealed class ClosedAttribute : FactAttribute
    {
        public ClosedAttribute() { if (Environment.IsPrivilegedProcess) Skip = "Nothing is closed to an administrator with every right, as GitHub's PC runs tests."; }
    }

    [Closed]
    public void An_update_waits_for_an_omnigraft_that_Windows_says_nothing_about()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft closed ");
        // A name of its own: it would count as running in other tests at the same time.
        const string name = "omnigraft-closed";
        var file = Path.Combine(folder.FullName, name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), file);
        using var process = Process.Start(new ProcessStartInfo(file, "/d /q") { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            const string nothing = @"C:\made up\cli";
            Assert.False(Updates.InUse(nothing, id => id == process.Id, name));
            Assert.True(Updates.InUse(folder.FullName, id => id == process.Id, name));
            // As when it runs as administrator.
            var its = new RawSecurityDescriptor("D:");
            var bytes = new byte[its.BinaryLength];
            its.GetBinaryForm(bytes, 0);
            Assert.True(SetKernelObjectSecurity(process.SafeHandle, 4, bytes));
            Assert.True(Updates.InUse(nothing, id => id == process.Id, name));
        }
        finally
        {
            process.Kill();
            process.WaitForExit();
            folder.Delete(recursive: true);
        }
    }

    [DllImport("advapi32.dll")] private static extern bool SetKernelObjectSecurity(SafeHandle handle, int what, byte[] its);

    [Fact]
    public void A_short_command_changed_meanwhile_is_told_and_left() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        backend.Shorts[row.Account.Name] = "seen-word";
        var dialog = await ShowShort(model, row);
        backend.Shorts[row.Account.Name] = "new-word";
        await dialog.RemoveAsync();
        Assert.Equal("new-word", backend.Shorts[row.Account.Name]);
        Assert.Equal(("It is new-word by now.", "new-word"), (dialog.WordText.Text, dialog.WordBox.Text));
        backend.Shorts[row.Account.Name] = "third-word";
        dialog.WordBox.Text = "typed-word";
        await dialog.SaveAsync();
        Assert.Equal("third-word", backend.Shorts[row.Account.Name]);
        Assert.Equal(("It is third-word by now.", "typed-word"), (dialog.WordText.Text, dialog.WordBox.Text));
        // Now it was seen.
        await dialog.SaveAsync();
        Assert.Equal("typed-word", backend.Shorts[row.Account.Name]);
        dialog.Close();
    });

    [Fact]
    public void Omnigraft_itself_is_made_known_only_by_its_own_button() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        var dialog = await ShowShort(model, row);
        Assert.True(dialog.ItselfLine.IsVisible && dialog.ItselfFolder.IsVisible);
        Assert.Equal(@"C:\made up\short-commands", dialog.ItselfFolder.Text);
        Assert.Contains("doesn’t work", dialog.ItselfLine.Note);
        Assert.Contains("PATH", (string)dialog.ItselfButton.Content);
        Assert.False(backend.HasItself || backend.IsInPath);
        await dialog.SetItselfAsync();
        dialog.UpdateLayout();
        Assert.True(backend.HasItself && backend.IsInPath);
        Assert.Equal("Open a new terminal to use omnigraft.", dialog.ItselfText.Text);
        Assert.False(dialog.ItselfFolder.IsVisible);
        Assert.DoesNotContain("doesn’t work", dialog.ItselfLine.Note);
        await dialog.SetItselfAsync();
        Assert.False(backend.HasItself);
        Assert.Equal("Removed the word omnigraft.", dialog.ItselfText.Text);
        // The folder is searched already, so nothing is asked about the PATH.
        Assert.DoesNotContain("PATH", (string)dialog.ItselfButton.Content);
        dialog.Close();
        backend.ItselfElsewhere = @"C:\tools\omnigraft.exe";
        dialog = await ShowShort(model, row);
        Assert.False(dialog.ItselfLine.IsVisible);
        dialog.Close();
    });

    [Fact]
    public void Another_accounts_folder_is_never_untied_and_a_missing_drive_hides_no_path() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        backend.Tied.Add(new(row.Provider, @"Q:\gone\src", row.Account, row.Account.Name));
        var dialog = await ShowShort(model, row);
        await Soon(dialog, () => Inside<Button>(dialog.FolderList).Any());
        var texts = Inside<TextBlock>(dialog.FolderList).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        Assert.Contains(@"Q:\gone\src", texts);
        Assert.Contains(((FolderLine)dialog.FolderList.Items[0]!).Problem, texts);
        var other = row.Account with { Name = "someone", Created = row.Account.Created.AddDays(1) };
        backend.Tied[0] = new(row.Provider, @"Q:\gone\src", other, other.Name);
        await dialog.UntieAsync(@"Q:\gone\src");
        Assert.Equal("someone", Assert.Single(backend.Tied).Name);
        Assert.Equal(("It is tied to “someone” by now.", false), (dialog.FolderNews.Text, dialog.FolderList.HasItems));
        dialog.Close();
    });

    [Fact]
    public void Last_terminal_folders_are_offered_also_when_the_project_folders_cannot_be_read() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        backend.LastFolders.Add(@"C:\work");
        backend.ProjectsProblem = new GraftException("projects.json can’t be read.");
        var dialog = new TerminalFolderDialog(null, model, row);
        await Show(dialog);
        await Soon(dialog, () => dialog.List.HasItems);
        Assert.Equal(@"C:\work", Assert.Single(dialog.List.Items.Cast<FolderLine>()).Folder);
        Assert.True(dialog.ListCard.IsVisible && dialog.ForgetButton.IsVisible && dialog.ProblemText.IsVisible);
        Assert.Contains("projects.json", dialog.ProblemText.Text);
        Assert.NotEmpty(dialog.Usual.Text);
        dialog.Close();
    });

    /// It runs from a folder of its own, so replacing the program does nothing to it.
    [Fact]
    public void An_update_does_not_wait_for_a_session_that_OmniGraft_opened()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft session ");
        var program = Path.Combine(folder.CreateSubdirectory("cli").FullName, "omnigraft.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), program);
        var its = SessionProgram.For(folder.CreateSubdirectory("own").FullName, program);
        Assert.NotEqual(program, its);
        using var session = Process.Start(new ProcessStartInfo(its, "/d /q") { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            Assert.False(Updates.InUse(Path.GetDirectoryName(program)!));
            Directory.Delete(Path.GetDirectoryName(program)!, recursive: true);
            Assert.False(session.HasExited);
        }
        finally { session.Kill(); session.WaitForExit(); }
        for (var tries = 0; tries < 50 && folder.Exists; tries++, folder.Refresh())
            try { folder.Delete(recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }

    [Fact]
    public void A_note_nobody_saw_is_not_written_over_after_another_problem() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        row.Account = row.Account with { Note = "seen" };
        var (dialog, _, save) = await DetailsFor(model, row);
        row.Account = row.Account with { Note = "from a command" };
        backend.DescribeProblem = new GraftException("Another OmniGraft is busy.");
        ((TextBox)dialog.FindName("NoteBox")).Text = "mine";
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        var problem = (TextBlock)dialog.FindName("Problem");
        await Soon(dialog, () => problem.IsVisible);
        Assert.Same(save, FocusManager.GetFocusedElement(dialog));
        var heard = new List<string>();
        void Hear(UIElement text) { if (text == problem) heard.Add(problem.Text); }
        MainWindow.Announced += Hear;
        (backend.DescribeProblem, backend.NoteMeanwhile) = (null, "from a command");
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => problem.Text.Contains("from a command"));
        MainWindow.Announced -= Hear;
        Assert.Contains("from a command", Assert.Single(heard));
        Assert.Same(dialog.FindName("NoteBox"), FocusManager.GetFocusedElement(dialog));
        Assert.Equal(["seen", "seen"], backend.DescribedFrom.Select(a => a.Note));
        dialog.Close();
    });

    [Fact]
    public void Details_save_no_square_before_a_note_that_was_changed_meanwhile() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        row.Account = row.Account with { Note = "seen" };
        var (dialog, tags, save) = await DetailsFor(model, row);
        var problem = (TextBlock)dialog.FindName("Problem");
        ((TextBox)dialog.FindName("NoteBox")).Text = "mine";
        ((TextBox)dialog.FindName("InitialsBox")).Text = "ZW";
        tags.Text = "fresh";
        backend.NoteMeanwhile = "from a command";
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => problem.Text.Contains("Nothing was saved"));
        Assert.Null(row.Account.Initials);
        // Now all but the square is saved, so trying again changes nothing else.
        (backend.NoteMeanwhile, backend.MarkProblem) = (null, new GraftException("marks.json can’t be read."));
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => problem.Text.Contains("marks.json"));
        Assert.StartsWith("Everything else here is saved.", problem.Text);
        Assert.Equal(("mine", "fresh"), (row.Account.Note, row.Account.Group));
        backend.MarkProblem = null;
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => !dialog.IsVisible);
        Assert.Equal(("mine", "fresh"), (backend.DescribedFrom[^1].Note, backend.DescribedFrom[^1].Group));
        Assert.Null(backend.Described!.Value.Group);
        Assert.Equal("ZW", row.Account.Initials);
    });

    [Fact]
    public void Without_a_PATH_of_its_own_the_person_is_told_what_to_add() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        (backend.CanAddToPath, backend.Shorts[row.Account.Name]) = (false, "my-word");
        var dialog = await ShowShort(model, row);
        Assert.True(dialog.PathLine.IsVisible);
        Assert.False(dialog.PathButton.IsVisible);
        Assert.Contains("yourself", dialog.PathLine.Note);
        dialog.Close();
    });

    [Fact]
    public void Project_folders_are_tied_and_untied_beside_the_list() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        var other = row.Account with { Name = "someone", Created = row.Account.Created.AddDays(1) };
        backend.Tied.Add(new(row.Provider, @"C:\taken", other, other.Name));
        var dialog = await ShowShort(model, row);
        Assert.False(dialog.FolderList.HasItems);
        await dialog.TieAsync(@"C:\taken");
        Assert.Equal(@"Tied C:\taken. It was tied to “someone” until now.", dialog.FolderNews.Text);
        // By another way it is the same folder.
        (backend.Tied[0], backend.Links[@"P:\taken"]) = (new(row.Provider, @"C:\taken", other, other.Name), @"C:\taken");
        await dialog.TieAsync(@"P:\taken");
        Assert.Equal(@"Tied P:\taken. It was tied to “someone” until now.", dialog.FolderNews.Text);
        backend.Links[@"C:\taken"] = @"P:\taken";
        await dialog.TieAsync(@"C:\taken");
        // The own one isn't lost.
        Assert.Equal(@"Tied C:\taken.", dialog.FolderNews.Text);
        await dialog.TieAsync(@"C:\gone");
        Assert.Equal("It is gone.", dialog.FolderNews.Text);
        await Soon(dialog, () => Inside<Button>(dialog.FolderList).Any());
        Assert.Single(dialog.FolderList.Items);
        Inside<Button>(dialog.FolderList).Single().RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => !dialog.FolderList.HasItems);
        Assert.Empty(backend.Tied);
        Assert.Equal(@"Untied C:\taken.", dialog.FolderNews.Text);
        dialog.Close();
    });

    [Fact]
    public void A_terminal_folder_says_whose_it_is_and_the_accounts_own_come_first() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        var other = row.Account with { Name = "someone", Created = row.Account.Created.AddDays(1) };
        backend.LastFolders.AddRange([@"C:\taken", @"C:\mine", @"C:\work"]);
        backend.Tied.AddRange([new(row.Provider, @"C:\taken", other, other.Name), new(row.Provider, @"C:\mine", row.Account, row.Account.Name)]);
        var dialog = new TerminalFolderDialog(null, model, row);
        await Show(dialog);
        await Soon(dialog, () => dialog.List.HasItems);
        Assert.Equal([@"C:\taken, tied to “someone”", @"C:\work"], dialog.List.Items.Cast<FolderLine>().Select(l => l.Under));
        Assert.True(dialog.Tied.IsVisible);
        Assert.Equal(@"C:\mine", Assert.Single(dialog.TiedList.Items.Cast<FolderLine>()).Folder);
        // Whoever opens it here has named the account.
        Inside<Button>(dialog.List).First().RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => !dialog.IsVisible);
        Assert.Equal((row.Account.Name, @"C:\taken"), Assert.Single(backend.OpenedTerminals));
    });

    [Fact]
    public void Details_save_from_what_the_person_saw_and_tell_of_a_note_changed_meanwhile() => OnWindowThread(async () =>
    {
        var (backend, model, row) = await WithTerminals();
        row.Account = row.Account with { Note = "seen" };
        var (dialog, _, save) = await DetailsFor(model, row);
        // Read again while the dialog is open.
        row.Account = row.Account with { Note = "from a command", Paused = true };
        backend.NoteMeanwhile = "from a command";
        var note = (TextBox)dialog.FindName("NoteBox");
        note.Text = "mine";
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        var problem = (TextBlock)dialog.FindName("Problem");
        await Soon(dialog, () => problem.Text.Contains("from a command"));
        Assert.Single(backend.DescribedFrom);
        Assert.Equal(("seen", false), (backend.DescribedFrom[0].Note, backend.DescribedFrom[0].Paused));
        Assert.True(dialog.IsVisible);
        Assert.Equal("mine", note.Text);
        save.RaiseEvent(new(ButtonBase.ClickEvent));
        await Soon(dialog, () => !dialog.IsVisible);
        Assert.Equal("mine", row.Account.Note);
    });
}
