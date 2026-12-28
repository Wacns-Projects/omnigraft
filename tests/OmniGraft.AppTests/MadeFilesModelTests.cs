using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

[Collection("Look")]
public sealed class MadeFilesModelTests
{
    public MadeFilesModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private const string Nas = @"\\nas";
    private static MadeFile File(string path, bool isClear = true) => new(path, AppTests.Now.AddMinutes(-5), isClear);
    private static MadeFilesModel Model(FakeBackend backend, params MadeFile[] files) => new(backend, "Title", files, @"C:\work\shop", hasHelpers: false, () => AppTests.Now);

    /// Another computer is looked at only once it is allowed.
    private static FakeBackend Networked(List<string> looked) => new()
    {
        LookingAtMade = (file, allowed) =>
        {
            if (file.Path.StartsWith(Nas, StringComparison.Ordinal) && !allowed.Contains(Nas)) return new(MadeState.Network, Nas);
            lock (looked) looked.Add(file.Name);
            return new(MadeState.Same, Real: file.Path);
        },
    };

    [Fact]
    public async Task The_files_are_grouped_by_folder_and_say_what_became_of_them()
    {
        await Task.Yield();
        var backend = new FakeBackend { LookingAtMade = (f, _) => new(f.Name switch { "b.ts" => MadeState.Gone, "c.txt" => MadeState.Changed, _ => MadeState.Same }) };
        var model = Model(backend, File(@"C:\work\shop\src\a.ts"), File(@"D:\else\c.txt"), File("odd?", isClear: false), File(@"C:\work\shop\src\b.ts"), File(@"C:\work\shop\d.md"));
        Assert.Equal([@"shop\src", "", @"D:\else", "shop", "Without a usable path"], model.Rows.Select(r => r.Heading));
        Assert.Equal(["a.ts", "b.ts", "c.txt", "d.md", "odd?"], model.Rows.Select(r => r.Name));
        Assert.Equal("Looked at 0 of 5.", model.Status);
        Assert.Contains("Looking…", model.Rows[0].Detail);
        Assert.True(await model.LookAsync());
        Assert.Equal("5 files. Changed since: 1. Not there: 1.", model.Status);
        Assert.EndsWith("· Not there", model.Rows[1].Detail);
        Assert.StartsWith(@"a.ts, shop\src, ", model.Rows[0].Spoken);
    }

    [Fact]
    public async Task What_could_start_something_is_only_shown_in_its_folder()
    {
        await Task.Yield();
        var backend = new FakeBackend();
        var model = Model(backend, File(@"C:\work\shop\run.ps1"), File(@"C:\work\shop\notes.txt"), File("odd?", isClear: false));
        await model.LookAsync();
        Assert.Equal((false, true), (model.CanOpen, model.CanShow));
        Assert.Contains("only shown in their folder", model.Why);
        await model.ActAsync(opens: true, _ => true, () => true);
        Assert.Empty(backend.MadeAsked);
        await model.ActAsync(opens: false, _ => true, () => true);
        Assert.Equal("Shown in Explorer.", model.Said);
        model.Selected = model.Rows[1];
        Assert.Equal((true, true, "", ""), (model.CanOpen, model.CanShow, model.Why, model.Said));
        await model.ActAsync(opens: true, _ => true, () => true);
        Assert.Equal(["show run.ps1", "open notes.txt"], backend.MadeAsked);
        model.Selected = model.Rows[2];
        Assert.Equal((false, false), (model.CanOpen, model.CanShow));
    }

    [Fact]
    public async Task Another_computer_is_asked_only_after_the_person_agreed()
    {
        await Task.Yield();
        var (looked, asked) = (new List<string>(), new List<string>());
        var backend = Networked(looked);
        var model = Model(backend, File(@"\\nas\share\a.txt"), File(@"\\nas\share\b.txt"));
        await model.LookAsync();
        Assert.Contains(Nas, model.Why);
        await model.ActAsync(opens: true, text => { asked.Add(text); return false; }, () => true);
        Assert.Empty(looked);
        Assert.Empty(backend.MadeAsked);
        Assert.Contains(Nas, Assert.Single(asked));
        await model.ActAsync(opens: true, _ => true, () => true);
        Assert.Equal(["open a.txt"], backend.MadeAsked);
        // The others there are looked at then, and nobody is asked again.
        for (var i = 0; model.Rows[1].Look!.State == MadeState.Network && i < 400; i++) await Task.Delay(5);
        Assert.Equal(MadeState.Same, model.Rows[1].Look!.State);
        model.Selected = model.Rows[1];
        await model.ActAsync(opens: false, _ => throw new InvalidOperationException("Asked again."), () => true);
        Assert.Equal(["open a.txt", "show b.txt"], backend.MadeAsked);
    }

    [Fact]
    public async Task A_file_that_went_meanwhile_is_not_opened_and_a_failure_is_said()
    {
        await Task.Yield();
        var state = MadeState.Same;
        var backend = new FakeBackend { LookingAtMade = (_, _) => new(state) };
        var model = Model(backend, File(@"C:\work\shop\notes.txt"));
        await model.LookAsync();
        state = MadeState.Gone;
        await model.ActAsync(opens: true, _ => true, () => true);
        Assert.Empty(backend.MadeAsked);
        Assert.Equal((false, true), (model.CanOpen, model.CanShow));
        Assert.StartsWith("The file isn’t there.", model.Why);
        Assert.Contains("another PC", model.Why);
        backend.MadeProblem = new GraftException("No program for it.");
        await model.ActAsync(opens: false, _ => true, () => true);
        Assert.Contains("No program for it.", model.Said);
        Assert.True(model.CanShow);
    }

    [Fact]
    public async Task Behind_a_link_that_is_not_understood_nothing_is_opened_or_shown()
    {
        await Task.Yield();
        var model = Model(new() { LookingAtMade = (_, _) => new(MadeState.Unclear) }, File(@"C:\work\shop\notes.txt"));
        await model.LookAsync();
        Assert.Equal((false, false), (model.CanOpen, model.CanShow));
        Assert.EndsWith("Not known, as a link leads there", model.Rows[0].Detail);
        Assert.StartsWith("There is a link in its path", model.Why);
    }

    [Fact]
    public void The_note_says_what_can_be_missing()
    {
        string Note(bool helpers, bool midway, bool gaps) => new MadeFilesModel(new FakeBackend(), "Title", [], "", helpers, () => AppTests.Now, midway, gaps).Note;
        const string always = "Files that a command made or changed can be missing here.";
        Assert.Equal(always, Note(false, false, false));
        Assert.Equal(always + " Those of helper agents are in their own conversations.", Note(true, false, false));
        Assert.Equal(always + " Those of the earlier part that wasn’t found are missing too.", Note(false, true, false));
        Assert.Equal(always + " A part of the conversation was too large to read, and its files can be missing too.", Note(false, false, true));
    }

    [Fact]
    public async Task Looking_again_says_so_beside_its_button_and_once_is_enough()
    {
        await Task.Yield();
        var (looks, wait) = (0, new ManualResetEventSlim(true));
        var backend = new FakeBackend { LookingAtMade = (_, _) => { Interlocked.Increment(ref looks); wait.Wait(); return new(MadeState.Same); } };
        var model = Model(backend, File(@"C:\work\shop\notes.txt"));
        await model.LookAsync();
        wait.Reset();
        var again = model.LookAgainAsync();
        Assert.Equal("Looking…", model.Said);
        Assert.False(await model.LookAgainAsync());
        Assert.Equal("Looking…", model.Said);
        wait.Set();
        Assert.True(await again);
        Assert.Equal(("Looked again.", 2), (model.Said, looks));
        // What a button did meanwhile stays.
        wait.Reset();
        again = model.LookAgainAsync();
        backend.LookingAtMade = (_, _) => new(MadeState.Same);
        await model.ActAsync(opens: false, _ => true, () => true);
        wait.Set();
        await again;
        Assert.Equal("Shown in Explorer.", model.Said);
    }

    [Fact]
    public async Task A_conversation_offers_its_files_only_when_there_are_any()
    {
        await Task.Yield();
        var backend = new FakeBackend { Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Go")], false) };
        var model = new ChatModel(backend, ChatModelTests.Made, now: () => AppTests.Now);
        await model.ReadAsync();
        Assert.Equal("", model.FilesText);
        backend.Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Go")], false) { Made = [File(@"X:\shop\a.ts"), File(@"X:\shop\b.ts")] };
        await model.ReadAsync();
        Assert.Equal("Fi_les (2)…", model.FilesText);
        Assert.Equal(2, model.ListFiles().Rows.Count);
        Assert.DoesNotContain("earlier part", model.ListFiles().Note);
        backend.Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Go")], true) { Made = [File(@"X:\shop\a.ts")], HasGaps = true };
        await model.ReadAsync();
        Assert.Contains("earlier part", model.ListFiles().Note);
        Assert.Contains("too large", model.ListFiles().Note);
    }

    [Fact]
    public void The_window_opens_from_the_conversation_and_acts_on_the_chosen_file() => TokensWindowTests.OnWindowThread(async () =>
    {
        var backend = new FakeBackend { Reading = _ => new([ChatModelTests.Step(0, StepKind.Prompt, "Go")], false) { Made = [File(@"X:\shop\a.txt"), File(@"X:\shop\b.exe")] } };
        var model = new ChatModel(backend, ChatModelTests.Made, now: () => AppTests.Now);
        var window = new ChatWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        await TokensWindowTests.Until(window, () => model.FilesText.Length > 0);
        var button = (Button)window.FindName("FilesButton");
        window.UpdateLayout();
        Assert.True(button.IsVisible);
        button.RaiseEvent(new(ButtonBase.ClickEvent));
        var list = Assert.Single(window.OwnedWindows.OfType<MadeFilesWindow>());
        var files = (MadeFilesModel)list.DataContext;
        await TokensWindowTests.Until(list, () => files.Status.StartsWith("2 files"));
        var open = (Button)list.FindName("OpenButton");
        Assert.True(open.IsEnabled);
        // The look takes as long as a slow drive does, in which the button is off.
        backend.LookingAtMade = (_, _) => { Thread.Sleep(200); return new(MadeState.Same); };
        list.Activate();
        Assert.True(open.Focus() && open.IsKeyboardFocused);
        open.RaiseEvent(new(ButtonBase.ClickEvent));
        await TokensWindowTests.Until(list, () => files.Said.Length > 0);
        Assert.True(open.IsKeyboardFocused);
        files.Selected = files.Rows[1];
        list.UpdateLayout();
        Assert.False(open.IsEnabled);
        Assert.True(((TextBlock)list.FindName("WhyText")).IsVisible);
        Assert.Equal(["open a.txt"], backend.MadeAsked);
        window.Close();
        Assert.False(list.IsVisible);
    });
}
