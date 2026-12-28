using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class ChatModelTests
{
    public ChatModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    internal static readonly Chat Made = new(Account.Default(Provider.Claude), "1", @"X:\1.jsonl", "Fix the total", @"X:\shop", AppTests.Now);

    internal static ChatStep Step(int number, StepKind kind, string text, string name = "", string call = "", bool failed = false) =>
        new(kind, AppTests.Now.AddMinutes(number), name, text, new(Made.File, number, 0)) { Call = call, Failed = failed };

    /// Prompt 0, thinking 1, two commands 2 and 3 whose results come the other way round, reply 6, picture 7, prompt 8, note 9.
    private static List<ChatStep> Steps() =>
    [
        Step(0, StepKind.Prompt, "Why is the total wrong?"), Step(1, StepKind.Thinking, "Look at the cart."),
        Step(2, StepKind.Command, "npm test", "Bash", "a"), Step(3, StepKind.Change, "- a\n+ b", "cart.ts", "b"),
        Step(4, StepKind.Result, "Changed.", "", "b"), Step(5, StepKind.Result, "2 failed", "", "a", failed: true),
        Step(6, StepKind.Reply, "It is fixed."), Step(7, StepKind.Picture, "", "cart.png"), Step(8, StepKind.Prompt, "Thanks. Round it too."), Step(9, StepKind.Note, "What was done so far", "Shortened here"),
    ];

    private static (ChatModel Model, FakeBackend Backend) Open(List<ChatStep> steps, string words = "", StepPlace? place = null, bool midway = false)
    {
        var backend = new FakeBackend { Reading = _ => new(steps, midway) };
        return (new(backend, Made, words, place, () => AppTests.Now) { Pause = TimeSpan.Zero }, backend);
    }

    [Fact]
    public void How_full_it_is_is_told_in_words()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new("en-US");
        try
        {
            string Of(ChatMemory? its, Provider provider = Provider.Claude) => ChatModel.MemoryOf(its, provider, AppTests.Now);
            Assert.Equal("", Of(null));
            Assert.Equal("Working memory: about 356 K of 1 M tokens. About 160 K was there at the start, 64 K was written by the model and 132 K came from results, messages and the app.", Of(new(356_000, 1_000_000, true, 160_000, 64_000, 132_000, 0, null, null)));
            Assert.Equal("Working memory: about 50 K of 200 K tokens (25%).", Of(new(50_000, 200_000, false, 0, 0, 0, 0, null, null), Provider.ChatGpt));
            Assert.Equal("Working memory: about 470 K tokens.", Of(new(470_000, null, false, 0, 0, 0, 0, null, null), Provider.Antigravity));
            Assert.StartsWith("Working memory: not known until the next reply. Shortened once on ", Of(new(null, 1_000_000, false, 0, 0, 0, 1, AppTests.Now, 367_000)));
            Assert.EndsWith(", at about 367 K.", Of(new(null, 1_000_000, false, 0, 0, 0, 1, AppTests.Now, 367_000)));
            Assert.Contains("Shortened 4 times, last on ", Of(new(1000, null, false, 0, 0, 0, 4, AppTests.Now, null)));
            Assert.Contains("right after it was shortened", Of(new(1000, null, true, 1000, 0, 0, 4, null, null)));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public async Task A_command_and_its_result_are_one_row()
    {
        var (model, _) = Open(Steps());
        await model.ReadAsync();
        Assert.Equal(["You", "Command: Bash", "File change: cart.ts", "Claude", "Picture: cart.png", "You", "Shortened here"], model.Rows.Select(r => r.Who));
        Assert.Equal(["npm test", "2 failed"], model.Rows[1].Texts.Select(t => t.Short));
        Assert.True(model.Rows[1].Failed);
        Assert.Contains("Failed, npm test, 2 failed", model.Rows[1].Spoken);
        Assert.False(model.Rows[2].Failed);
        // What the app added is only named until somebody asks.
        Assert.Equal(("", true, "Show the text"), (model.Rows[6].Texts[0].Short, model.Rows[6].HasMore, model.Rows[6].MoreText));
        Assert.Equal(2, model.Prompts.Count);
        Assert.True(model.IsReady);
    }

    [Fact]
    public async Task Another_place_can_be_asked_for_while_the_first_search_goes_on()
    {
        var steps = Steps();
        var (model, backend) = Open(steps, "total", steps[0].Place);
        using var goOn = new ManualResetEventSlim();
        backend.Finding = words =>
        {
            if (words == "total") goOn.Wait(TimeSpan.FromSeconds(20));
            return words == "total" ? [steps[0].Place] : [steps[6].Place, steps[8].Place];
        };
        var reading = model.ReadAsync();
        while (model.FoundText != "Searching…") await Task.Delay(5);
        var showing = model.ShowAsync("it", steps[8].Place);
        await showing.WaitAsync(TimeSpan.FromSeconds(10));
        goOn.Set();
        await reading;
        Assert.Equal((steps[8].Place, "it", "2 of 2"), (model.Selected!.Step.Place, model.Words, model.FoundText));
        // Nothing is left for the next reading to go to.
        model.Selected = model.Rows[0];
        await model.ReadAsync();
        Assert.Equal(0, model.Selected!.Number);
    }

    [Fact]
    public async Task The_place_asked_for_last_wins()
    {
        var steps = Steps();
        steps[0] = steps[0] with { IsCut = true };
        var (model, backend) = Open(steps);
        await model.ReadAsync();
        using var goOn = new ManualResetEventSlim();
        backend.WholeSteps[steps[0].Place] = "Why is the total wrong? It is odd.";
        backend.ReadingStep = _ => goOn.Wait(TimeSpan.FromSeconds(20));
        backend.Finding = _ => [steps[0].Place, steps[6].Place];
        var slow = model.ShowAsync("it", steps[0].Place);
        await model.ShowAsync("it", steps[6].Place);
        goOn.Set();
        await slow;
        Assert.Equal((steps[6].Place, "2 of 2"), (model.Selected!.Step.Place, model.FoundText));
    }

    [Fact]
    public async Task It_goes_on_in_another_folder_when_its_own_is_gone()
    {
        var (model, backend) = Open(Steps());
        backend.Resuming = _ => new("Its folder is gone.") { NeedsFolder = true };
        await model.ReadAsync();
        while (model.ResumeText.Length == 0) await Task.Delay(5);
        Assert.Equal((false, true), (model.CanResume, model.CanResumeElsewhere));
        Assert.Equal("", await model.ResumeAsync(_ => true));
        backend.Careful = "It is open.";
        Assert.Equal("", await model.ResumeAsync(_ => false, @"X:\new"));
        Assert.Empty(backend.Resumed);
        var said = await model.ResumeAsync(_ => true, @"X:\new");
        Assert.StartsWith(@"Opened in X:\new.", said);
        Assert.Contains(@"/cd X:\new", said);
        Assert.Equal([@"X:\new"], backend.ResumedIn);

        var agy = new ChatModel(backend, Made with { Home = Account.Default(Provider.Antigravity) }) { Pause = TimeSpan.Zero };
        await agy.ReadAsync();
        while (agy.ResumeText.Length == 0) await Task.Delay(5);
        Assert.False(agy.CanResumeElsewhere);
    }

    [Theory]
    [InlineData(Provider.Antigravity, false)]
    [InlineData(Provider.Kimi, true)]
    [InlineData(Provider.Grok, true)]
    public async Task Only_for_Kimi_and_Grok_it_says_what_cannot_be_done(Provider app, bool says)
    {
        var model = new ChatModel(new FakeBackend { Resuming = _ => new(null, @"X:\shop") }, Made with { Home = Account.Default(app) }) { Pause = TimeSpan.Zero };
        await model.ReadAsync();
        while (model.ResumeText.Length == 0) await Task.Delay(5);
        var goes = $@"Goes on as {Providers.Label(app)}: Default in X:\shop";
        Assert.Equal(says ? $"{goes}\nOmniGraft can’t continue conversations of {Providers.Label(app)} in another folder." : goes, model.ResumeText);
    }

    [Fact]
    public async Task A_copy_goes_on_without_a_question_and_not_for_Antigravity()
    {
        var (model, backend) = Open(Steps());
        backend.Careful = "It is open.";
        Assert.Equal("", await model.ResumeCopyAsync());
        await model.ReadAsync();
        while (!model.CanResumeCopy) await Task.Delay(5);
        Assert.StartsWith("Opened a copy", await model.ResumeCopyAsync());
        Assert.Equal((1, 0), (backend.Copies.Count, backend.Resumed.Count));
        // The conversation itself wasn't opened, so resuming it asks only what it asked before.
        Assert.Empty(model.Resumed);
        backend.NoTerminal = "Nothing to run.";
        Assert.Equal("Nothing to run.", await model.ResumeCopyAsync());

        var agy = new ChatModel(backend, Made with { Home = Account.Default(Provider.Antigravity) }) { Pause = TimeSpan.Zero };
        await agy.ReadAsync();
        while (!agy.CanResume) await Task.Delay(5);
        Assert.False(agy.CanResumeCopy);
    }

    /// Kimi refuses one that is open, so nothing says that a copy is safe or already there.
    [Theory, InlineData(Provider.Kimi, false), InlineData(Provider.Grok, true)]
    public async Task Only_Kimi_copies_none_that_is_open(Provider app, bool isSafe)
    {
        var model = new ChatModel(new FakeBackend(), Made with { Home = Account.Default(app) }) { Pause = TimeSpan.Zero };
        await model.ReadAsync();
        while (!model.CanResumeCopy) await Task.Delay(5);
        Assert.Equal(isSafe, model.IsCopySafe);
        Assert.StartsWith(isSafe ? "Opened a copy" : "Kimi makes the copy in a terminal. If this conversation is open elsewhere, close it there first.", await model.ResumeCopyAsync());
    }

    [Fact]
    public async Task It_goes_on_as_the_account_that_lists_it()
    {
        var (model, backend) = Open(Steps());
        Assert.Equal("", model.ListerText);
        var other = new Account { Provider = Provider.Claude, Name = "my_work", DataDir = @"X:\work" };
        model = new ChatModel(backend, Made with { ListedBy = other }, now: () => AppTests.Now);
        await model.ReadAsync();
        while (!model.CanResume) await Task.Delay(5);
        // One underscore would underline the letter behind it.
        Assert.Equal("Resume as my__work", model.ListerText);
        backend.Careful = "It is open.";
        Assert.Equal("", await model.ResumeAsync(_ => false, asLister: true));
        Assert.Null(backend.Signer);
        Assert.StartsWith("Opened in a terminal as Claude: my_work, whose limits are used.", await model.ResumeAsync(_ => true, asLister: true));
        Assert.Same(other, backend.Signer);
    }

    [Fact]
    public async Task It_goes_on_in_a_terminal_only_after_a_yes()
    {
        var (model, backend) = Open(Steps());
        Assert.False(model.CanResume);
        await model.ReadAsync();
        while (model.ResumeText.Length == 0) await Task.Delay(5);
        Assert.Equal((true, @"Goes on as Claude: Default in X:\shop"), (model.CanResume, model.ResumeText));
        Assert.Equal("Opened in a terminal.", await model.ResumeAsync(_ => throw new InvalidOperationException("There was nothing to ask.")));
        backend.Careful = "It is open.";
        var asked = new List<string>();
        Assert.Equal("", await model.ResumeAsync(text => { asked.Add(text); return false; }));
        Assert.Single(backend.Resumed);
        Assert.Equal("Opened in a terminal.", await model.ResumeAsync(text => { asked.Add(text); return true; }));
        Assert.Equal((2, 2, "It is open."), (backend.Resumed.Count, asked.Count, asked[0]));
        // The tool may not have said yet that it opened it.
        backend.Careful = null;
        Assert.Equal("", await model.ResumeAsync(text => { asked.Add(text); return false; }));
        Assert.Contains("already opened this conversation in a terminal", asked[^1]);
        // Also in another window for it.
        var again = new ChatModel(backend, Made) { Pause = TimeSpan.Zero, Resumed = model.Resumed };
        await again.ReadAsync();
        while (!again.CanResume) await Task.Delay(5);
        Assert.Equal("", await again.ResumeAsync(text => { asked.Add(text); return false; }));
        Assert.Equal((2, 4), (backend.Resumed.Count, asked.Count));
        // By now Claude Code itself says whether it is open. Codex never does.
        var late = new ChatModel(backend, Made, now: () => AppTests.Now.AddMinutes(2)) { Pause = TimeSpan.Zero, Resumed = model.Resumed };
        var codex = Made with { Home = Account.Default(Provider.ChatGpt) };
        model.Resumed[codex.Key] = AppTests.Now;
        var other = new ChatModel(backend, codex, now: () => AppTests.Now.AddHours(2)) { Pause = TimeSpan.Zero, Resumed = model.Resumed };
        await Task.WhenAll(late.ReadAsync(), other.ReadAsync());
        while (!late.CanResume || !other.CanResume) await Task.Delay(5);
        Assert.DoesNotContain("already", await late.CopyResumeAsync(_ => { }));
        Assert.Contains("already", await other.CopyResumeAsync(_ => { }));
        backend.Careful = "It is open.";
        var copied = "";
        Assert.Equal("Copied. Paste it into PowerShell. It is open.", await model.CopyResumeAsync(text => copied = text));
        Assert.Equal("continue 1", copied);
        backend.NoTerminal = "Nothing to run.";
        Assert.Equal("Nothing to run.", await model.ResumeAsync(_ => true));
        Assert.Equal("Nothing to run.", await model.CopyResumeAsync(_ => { }));
    }

    [Fact]
    public async Task A_command_can_be_copied_meanwhile_and_a_closed_window_asks_nothing()
    {
        var (model, backend) = Open(Steps());
        await model.ReadAsync();
        while (!model.CanResume) await Task.Delay(5);
        using var goOn = new ManualResetEventSlim();
        var looking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        backend.LookingAtCaution = () => { if (looking.TrySetResult()) goOn.Wait(TimeSpan.FromSeconds(20)); };
        backend.Careful = "It is open.";
        var resuming = model.ResumeAsync(_ => throw new InvalidOperationException("The window is closed."));
        await looking.Task;
        var copied = "";
        Assert.StartsWith("Copied.", await model.CopyResumeAsync(text => copied = text));
        Assert.Equal("continue 1", copied);
        model.Close();
        goOn.Set();
        Assert.Equal("", await resuming);
        Assert.Empty(backend.Resumed);
    }

    [Fact]
    public async Task It_is_saved_as_a_page_or_text_with_what_is_shown()
    {
        var steps = Steps();
        steps[0] = Step(0, StepKind.Prompt, "<script>alert(1)</script> & \"why\"");
        steps.Add(Step(10, StepKind.Reply, "cut") with { IsCut = true });
        var (model, backend) = Open(steps);
        await model.ReadAsync();
        backend.WholeSteps[steps[^1].Place] = new string('x', 5000) + "end";
        backend.ChatPicture = [0x89, 0x50, 0x4E, 0x47, 1];
        var folder = Directory.CreateTempSubdirectory("og-export-").FullName;
        try
        {
            var (page, text) = (Path.Combine(folder, "a.html"), Path.Combine(folder, "a.txt"));
            Assert.StartsWith("Saved with the whole text of each step, the account’s name and the folder. It can hold passwords", await model.SaveAsync(page, new Progress<double>()));
            var html = File.ReadAllText(page);
            Assert.DoesNotContain("<script", html);
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;why&quot;", html);
            Assert.Contains("default-src 'none'", html);
            Assert.Contains("src=\"data:image/png;base64,iVBORwE=\"", html);
            Assert.Contains("xend</pre></details>", html);
            Assert.DoesNotContain("Look at the cart.", html);
            Assert.Contains("Left out: thinking.", html);
            Assert.Contains($"{AppTests.Now.Year}</p>", html);
            // Something else under the name of a picture.
            backend.ChatPicture = "<svg onload=x>"u8.ToArray();
            model.ShowsCommands = false;
            await model.SaveAsync(page, new Progress<double>());
            html = File.ReadAllText(page);
            Assert.Contains("This picture can’t be shown.", html);
            Assert.DoesNotContain("npm test", html);
            await model.SaveAsync(text, new Progress<double>());
            Assert.StartsWith($"Fix the total{Environment.NewLine}Claude: Default", File.ReadAllText(text));
            Assert.Contains("xend", File.ReadAllText(text));
            Assert.Contains("(The picture isn’t in this text.)", File.ReadAllText(text));
            // The record is gone or lost a line. All that is known is saved, and the file says what isn't.
            foreach (var left in new Func<Chat, IEnumerable<ChatStep>>[] { _ => throw new FileNotFoundException(), _ => steps[..^1] })
            {
                backend.StillThere = left;
                Assert.Contains("Some of it is missing", await model.SaveAsync(page, new Progress<double>()));
                html = File.ReadAllText(page);
                Assert.Contains("The rest isn’t on the PC any more.", html);
                Assert.Contains("It is fixed.", html);
                Assert.EndsWith("</html>\n", html);
            }
            backend.StillThere = null;
            // What was there stays when the new file can't be written, and nothing unfinished is left.
            using (new FileStream(text, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.DoesNotContain("Saved", await model.SaveAsync(text, new Progress<double>()));
            Assert.Contains("xend", File.ReadAllText(text));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("Fix: a/b \"now\"?", "Fix a b now")]
    [InlineData("Move to v1.2", "Move to v1 2")]
    [InlineData("...", "conversation")]
    [InlineData("Ends with a dot.", "Ends with a dot")]
    public void A_title_makes_a_file_name(string title, string name) => Assert.Equal(name, ChatExport.NameFor(title));

    [Fact]
    public async Task What_cannot_go_on_says_why()
    {
        var (model, backend) = Open(Steps());
        backend.Resuming = _ => new("Its folder is gone.");
        await model.ReadAsync();
        while (model.ResumeText.Length == 0) await Task.Delay(5);
        Assert.Equal((false, "Its folder is gone.", ""), (model.CanResume, model.ResumeText, await model.ResumeAsync(_ => true)));
        Assert.Empty(backend.Resumed);
        // The folder came back.
        backend.Resuming = c => new(null, c.Folder) { Note = "Whose limits." };
        await model.ReadAsync();
        while (!model.CanResume) await Task.Delay(5);
        Assert.Equal("Goes on as Claude: Default in X:\\shop\nWhose limits.", model.ResumeText);
    }

    [Fact]
    public async Task A_result_without_its_command_and_two_with_one_name_stay()
    {
        var (model, _) = Open([Step(0, StepKind.Result, "alone", "", "x"), Step(1, StepKind.Command, "c", "Bash", "y"), Step(2, StepKind.Result, "one", "", "y"), Step(3, StepKind.Result, "two", "", "y")]);
        await model.ReadAsync();
        Assert.Equal(["Result", "Command: Bash", "Result"], model.Rows.Select(r => r.Who));
    }

    [Fact]
    public async Task A_prompt_that_was_sent_again_leads_to_the_one_before()
    {
        var chat = new Chat(new() { Provider = Provider.Claude, Name = "" }, "1", @"C:\new.jsonl", "Shop", "", AppTests.Now);
        ChatStep Prompt(string text, string after, long offset, string file = @"C:\new.jsonl") => new(StepKind.Prompt, AppTests.Now, "", text, new(file, offset, 0)) { After = after };
        var backend = new FakeBackend
        {
            Reading = _ => new([Prompt("One", "", 0, @"C:\old.jsonl"), Prompt("Two", "x", 1), Prompt("Two!", "x", 2), Prompt("Two?", "x", 3), Prompt("Three", "", 4), Prompt("Four", "y", 5)], false),
            Others = _ => Enumerable.Range(0, 7).Select(i => chat with { Id = $"{i}", Title = i == 0 ? "" : $"Shop {i}" }).ToList(),
        };
        var model = new ChatModel(backend, chat, now: () => AppTests.Now);
        await model.ReadAsync();
        Assert.Equal([null, null, "Two", "Two!", null, null], model.Rows.Select(s => s.Earlier?.Step.Text));
        Assert.Contains("sent again from the same point", model.Rows[2].Spoken);
        Assert.StartsWith("The beginning comes from an earlier record, from ", model.Midway);
        await model.GoAsync(model.Rows[3].Earlier!.Step.Place);
        Assert.Same(model.Rows[2], model.Selected);
        for (var i = 0; i < 500 && model.OthersText.Length == 0; i++) await Task.Delay(10);
        Assert.Equal((5, "Shares a part with 7 conversations. The newest are:"), (model.Others.Count, model.OthersText));
        Assert.StartsWith("Conversation without a title (", model.Others[0].Text);
        Assert.StartsWith("Shop 1 (", model.Others[1].Text);
    }

    /// Codex can save the pictures of a prompt in the line before it. The picture a command gave stands there too, and isn't part of the prompt.
    [Fact]
    public async Task Pictures_in_a_line_of_their_own_go_with_their_prompt()
    {
        var offset = 0;
        ChatStep Step(StepKind kind, string text = "", bool sent = false, int back = 0) => new(kind, AppTests.Now, "", text, new(@"C:\new.jsonl", offset++, 0)) { IsSent = sent, TakesBack = back };
        var steps = new List<ChatStep>
        {
            Step(StepKind.Prompt, "One"), Step(StepKind.Picture, "of a command"), Step(StepKind.Picture, "sent", sent: true), Step(StepKind.Prompt, "Two"),
            Step(StepKind.Note, back: 1), Step(StepKind.Prompt, "Three"),
        };
        var model = new ChatModel(new FakeBackend { Reading = _ => new(steps, false) }, Made, now: () => AppTests.Now);
        await model.ReadAsync();
        model.Version = model.Versions[1];
        Assert.Equal(["One", "of a command", "", "Three"], model.Rows.Select(r => r.Step.Text));

        // The step the person looks at is taken back, and the latest version stays chosen.
        model.Selected = model.Rows[^1];
        StepRow? went = null;
        model.Moved += (row, _) => went = row;
        steps.AddRange([Step(StepKind.Note, back: 1), Step(StepKind.Prompt, "Four")]);
        await model.ReadAsync();
        Assert.Equal("Latest version", model.Version!.Text);
        Assert.Equal(["One", "of a command", "", "", "Four"], model.Rows.Select(r => r.Step.Text));
        Assert.Contains(went, model.Rows);
    }

    [Fact]
    public async Task One_version_can_be_shown_alone()
    {
        var chat = new Chat(new() { Provider = Provider.Claude, Name = "" }, "1", @"C:\new.jsonl", "Shop", "", AppTests.Now);
        var offset = 0;
        ChatStep Step(StepKind kind, string text, string after = "", int back = 0) => new(kind, AppTests.Now, "", text, new(@"C:\new.jsonl", offset++, 0)) { After = after, TakesBack = back };
        var steps = new List<ChatStep>
        {
            Step(StepKind.Prompt, "One", "a"), Step(StepKind.Reply, "1"), Step(StepKind.Prompt, "Two", "b"), Step(StepKind.Reply, "2"), Step(StepKind.Prompt, "Three", "c"),
            // Goes back over two prompts at once, and the third is gone with them.
            Step(StepKind.Prompt, "Two!", "b"), Step(StepKind.Reply, "2!"),
            Step(StepKind.Note, "", back: 1), Step(StepKind.Prompt, "Four"),
        };
        var model = new ChatModel(new FakeBackend { Reading = _ => new(steps, false) }, chat, now: () => AppTests.Now);
        await model.ReadAsync();
        string[] Texts() => model.Rows.Select(r => r.Step.Text).ToArray();
        Assert.Equal((9, "All together"), (model.Rows.Count, model.Version!.Text));
        Assert.Equal(4, model.Versions.Count);
        Assert.StartsWith("Version 2, until ", model.Versions[2].Text);
        Assert.EndsWith(": Two!", model.Versions[2].Text);

        model.Version = model.Versions[1];
        Assert.Equal(["One", "1", "", "Four"], Texts());
        Assert.Equal(["One", "Four"], model.Prompts.Select(p => p.Row.Step.Text));
        Assert.Equal("5 of 9 steps are only in other versions.", model.VersionText);
        model.Version = model.Versions[2];
        Assert.Equal(["One", "1", "Two!", "2!"], Texts());
        model.Version = model.Versions[3];
        Assert.Equal(["One", "1", "Two", "2", "Three"], Texts());
        // A step of another version brings that one.
        await model.GoAsync(steps[6].Place);
        Assert.Equal((model.Versions[2], "2!"), (model.Version, model.Selected!.Step.Text));

        // The latest stays the latest when the conversation goes on.
        model.Version = model.Versions[1];
        steps.Add(Step(StepKind.Reply, "4"));
        await model.ReadAsync();
        Assert.Equal(["One", "1", "", "Four", "4"], Texts());
        // The list on screen hands back nothing while it is filled.
        model.Version = null;
        Assert.Equal(5, model.Rows.Count);

        // Each prompt has a picture, which is in the same line.
        ChatStep At(StepKind kind, long line, int part, string text = "", string after = "") => new(kind, AppTests.Now, "", text, new(@"C:\new.jsonl", line, part)) { After = after };
        steps = [Step(StepKind.Prompt, "One"), At(StepKind.Picture, 900, 0), At(StepKind.Prompt, 900, 1, "Two", "b"), At(StepKind.Picture, 901, 0), At(StepKind.Prompt, 901, 1, "Two!", "b")];
        await model.ReadAsync();
        model.Version = model.Versions[1];
        Assert.Equal([0, 901, 901], model.Rows.Select(r => r.Step.Place.Offset < 900 ? 0 : r.Step.Place.Offset));
        model.Version = model.Versions[2];
        Assert.Equal([0, 900, 900], model.Rows.Select(r => r.Step.Place.Offset < 900 ? 0 : r.Step.Place.Offset));

        // More than there were.
        steps = [Step(StepKind.Prompt, "One"), Step(StepKind.Note, "", back: 9), Step(StepKind.Prompt, "Two")];
        await model.ReadAsync();
        // One that is gone gives all of them.
        Assert.Null(model.Version!.Shows);
        model.Version = model.Versions[1];
        Assert.Equal(["", "Two"], Texts());
        steps = [Step(StepKind.Note, "", back: 1), Step(StepKind.Prompt, "One")];
        await model.ReadAsync();
        Assert.False(model.HasVersions);
        Assert.Equal(2, model.Rows.Count);
    }

    [Fact]
    public async Task Kinds_can_be_hidden()
    {
        var (model, _) = Open(Steps());
        await model.ReadAsync();
        model.ShowsThinking = true;
        Assert.Contains(model.Rows, r => r.Who == "Claude, thinking");
        (model.ShowsMessages, model.ShowsCommands, model.ShowsPictures, model.ShowsThinking) = (false, false, false, false);
        Assert.Equal("File change: cart.ts", Assert.Single(model.Rows).Who);
        model.ShowsChanges = false;
        Assert.Empty(model.Rows);
        Assert.NotEqual("", model.State);
        // Going to a hidden prompt shows it.
        await model.GoToPromptAsync(back: false);
        Assert.Equal((true, 0), (model.ShowsMessages, model.Selected!.Number));
        await model.GoToPromptAsync(back: false);
        Assert.Equal("Thanks. Round it too.", model.Selected.Step.Text);
        await model.GoToPromptAsync(back: false);
        Assert.Equal("Thanks. Round it too.", model.Selected.Step.Text);
        await model.GoToPromptAsync(back: true);
        Assert.Equal(0, model.Selected.Number);
        Assert.Equal("", model.State);
    }

    [Fact]
    public async Task Find_goes_round_and_opens_text_that_was_cut()
    {
        var steps = Steps();
        steps[5] = steps[5] with { IsCut = true };
        var (model, backend) = Open(steps);
        backend.WholeSteps[steps[5].Place] = "2 failed and much more total";
        // The last place was written after the conversation was read.
        backend.Finding = _ => [steps[0].Place, steps[1].Place, steps[5].Place, steps[5].Place, new(Made.File, 99, 0)];
        await model.ReadAsync();
        var moves = new List<(int, StepPlace?)>();
        model.Moved += (row, place) => moves.Add((row.Number, place));
        model.Words = "total";
        await model.StepAsync();
        Assert.Equal(("1 of 3", true), (model.FoundText, model.CanStep));
        // Thinking is hidden at first, but what is counted can be reached.
        await model.StepAsync();
        Assert.Equal(("2 of 3", true), (model.FoundText, model.ShowsThinking));
        await model.StepAsync();
        Assert.Equal(("3 of 3", true), (model.FoundText, model.Selected!.IsOpen));
        Assert.Equal(["npm test", "2 failed and much more total"], model.Selected.Texts.Select(t => t.Whole));
        await model.StepAsync();
        await model.StepAsync(back: true);
        Assert.Equal("3 of 3", model.FoundText);
        Assert.Equal([(0, steps[0].Place), (1, steps[1].Place), (2, steps[5].Place), (0, steps[0].Place), (2, steps[5].Place)], moves);
        // From where the person is now.
        model.Selected = model.Rows[^1];
        await model.StepAsync(back: true);
        Assert.Equal("3 of 3", model.FoundText);
        model.Words = "";
        Assert.Equal(("", false), (model.FoundText, model.CanStep));
    }

    [Fact]
    public async Task An_outdated_search_is_dropped()
    {
        var (model, backend) = Open(Steps());
        using var slow = new ManualResetEventSlim();
        using var begun = new ManualResetEventSlim();
        backend.Finding = words =>
        {
            if (words != "a") return [];
            begun.Set();
            slow.Wait(TimeSpan.FromSeconds(10));
            return [new(Made.File, 0, 0)];
        };
        await model.ReadAsync();
        model.Words = "a";
        await Task.Run(() => begun.Wait(TimeSpan.FromSeconds(10)));
        model.Words = "ab";
        await model.StepAsync();
        slow.Set();
        await Task.Delay(50);
        Assert.Equal(("Nothing found", false), (model.FoundText, model.CanStep));
        backend.Finding = _ => throw new IOException("Busy.");
        model.Words = "abc";
        await model.StepAsync();
        Assert.StartsWith("The search didn’t work.", model.FoundText);
    }

    [Fact]
    public async Task It_opens_at_the_place_a_search_found()
    {
        var steps = Steps();
        var (model, backend) = Open(steps, "cart", steps[1].Place);
        backend.Finding = _ => [steps[0].Place, steps[1].Place];
        (StepRow? Row, StepPlace? Place) went = default;
        model.Moved += (row, place) => went = (row, place);
        await model.ReadAsync();
        Assert.Equal((1, steps[1].Place, true, "2 of 2"), (went.Row!.Number, went.Place, model.ShowsThinking, model.FoundText));
    }

    [Fact]
    public async Task Reading_again_keeps_the_place_and_the_kinds()
    {
        var steps = Steps();
        var (model, backend) = Open(steps);
        await model.ReadAsync();
        model.ShowsPictures = false;
        await model.GoAsync(steps[8].Place);
        steps.Add(Step(10, StepKind.Reply, "More"));
        await model.ReadAsync();
        Assert.Equal((steps[8].Place, false, "More"), (model.Selected!.Step.Place, model.ShowsPictures, model.Rows[^1].Step.Text));
        // What was read stays when it can't be read again.
        backend.Reading = _ => throw new FileNotFoundException();
        await model.ReadAsync();
        Assert.StartsWith("This conversation isn’t on the PC any more.", model.Problem);
        Assert.Equal(("More", false), (model.Rows[^1].Step.Text, model.IsReading));
    }

    [Fact]
    public async Task What_cannot_be_read_is_said()
    {
        var (model, _) = Open([], midway: true);
        await model.ReadAsync();
        Assert.Equal("OmniGraft can’t read this conversation. It may be from a newer version of Claude Code.", model.Problem);
        Assert.Equal("An earlier part of this conversation wasn’t found on this PC.", model.Midway);
        (model, var backend) = Open([Step(0, StepKind.Reply, "cut") with { IsCut = true }]);
        await model.ReadAsync();
        await model.ToggleAsync(model.Rows[0]);
        Assert.Equal(("The rest isn’t on the PC any more.", false), (model.Rows[0].Answer, model.Rows[0].IsOpen));
        Assert.EndsWith("cut…", await model.CopyAsync(model.Rows));
        backend.WholeSteps[new(Made.File, 0, 0)] = "cut no more";
        await model.ToggleAsync(model.Rows[0]);
        Assert.Equal(("", "cut no more"), (model.Rows[0].Answer, model.Rows[0].Texts[0].Whole));
        Assert.EndsWith("cut no more", await model.CopyAsync(model.Rows));
        await model.ToggleAsync(model.Rows[0]);
        Assert.Equal(("", false), (model.Rows[0].Texts[0].Whole, model.Rows[0].IsOpen));
    }

    [Fact]
    public async Task A_slow_text_does_not_take_somebody_back_who_went_on()
    {
        var steps = Steps();
        steps[0] = steps[0] with { IsCut = true };
        var (model, backend) = Open(steps);
        backend.WholeSteps[steps[0].Place] = "the whole text";
        await model.ReadAsync();
        var moves = 0;
        model.Moved += (_, _) => moves++;
        // The row is opened on this thread, just before going there. Somebody chooses another one meanwhile.
        model.Rows[0].PropertyChanged += (_, _) => model.Selected = model.Rows[^1];
        await model.GoAsync(steps[0].Place, open: true);
        Assert.Equal((0, model.Rows[^1]), (moves, model.Selected));
    }

    [Fact]
    public async Task A_huge_text_shows_the_part_with_the_words()
    {
        var (model, backend) = Open([Step(0, StepKind.Reply, "x") with { IsCut = true }]);
        var place = new StepPlace(Made.File, 0, 0);
        backend.WholeSteps[place] = new string('a', 1_000_000) + "needle" + new string('b', 1_000_000);
        backend.Finding = _ => [place];
        await model.ReadAsync();
        var row = model.Rows[0];
        await model.ToggleAsync(row);
        Assert.Equal((ChatModel.LongestShown, true, false), (row.Texts[0].Whole.Length, row.PartText.Length > 0, row.Texts[0].Whole.Contains("needle")));
        model.Words = "needle";
        await model.StepAsync();
        Assert.Contains("needle", row.Texts[0].Whole);
        Assert.Contains("needle", await model.CopyAsync([row]));
    }

    [Fact]
    public async Task Closing_the_window_drops_the_answer()
    {
        var (model, backend) = Open(Steps());
        backend.Reading = _ => { model.Close(); return new(Steps(), false); };
        await model.ReadAsync();
        Assert.Empty(model.Rows);
        Assert.Equal("", model.Problem);
    }

    private static byte[] Png(int width, int height)
    {
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(width, height, 300, 300, PixelFormats.Gray8, null, new byte[width * height], width)) } };
        using var stream = new MemoryStream();
        png.Save(stream);
        return stream.ToArray();
    }

    [Fact]
    public async Task Only_the_last_pictures_are_kept()
    {
        var (model, backend) = Open(Enumerable.Range(0, 30).Select(n => Step(n, StepKind.Picture, "")).ToList());
        backend.ChatPicture = Png(2000, 100);
        await model.ReadAsync();
        Assert.All(model.Rows, r => Assert.Equal("Loading the picture…", r.PictureText));
        for (var i = 0; i < 25; i++)
        {
            await model.SeeAsync([model.Rows[i]]);
            // One that is looked at now and then stays.
            await model.SeeAsync([model.Rows[0]]);
        }
        Assert.Equal(ChatModel.MostPictures, model.Rows.Count(r => r.Picture is not null));
        Assert.True(model.Rows[0].Picture is not null && model.Rows[24].Picture is not null && model.Rows[1].Picture is null);
        var row = model.Rows[24];
        Assert.Equal((ChatModel.SmallWidth * 2, ChatModel.SmallWidth, "Show larger"), (row.Picture!.PixelWidth, row.PictureWidth, row.MoreText));
        await model.ToggleAsync(row);
        Assert.Equal((ChatModel.LargeWidth, ChatModel.LargeWidth, "Show smaller"), (row.Picture!.PixelWidth, row.PictureWidth, row.MoreText));
        // More on screen than are kept must not load each other away for ever.
        await model.SeeAsync(model.Rows).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(model.Rows, r => Assert.NotNull(r.Picture));
    }

    [Fact]
    public async Task A_broken_picture_shows_words()
    {
        foreach (var bytes in new byte[]?[] { null, [], [1, 2, 3], Png(40, 40)[..60], "<svg xmlns='http://www.w3.org/2000/svg'><image href='http://example.com/a.png'/></svg>"u8.ToArray() })
        {
            var (model, backend) = Open([Step(0, StepKind.Picture, "")]);
            backend.ChatPicture = bytes;
            await model.ReadAsync();
            await model.SeeAsync(model.Rows);
            Assert.Equal(("This picture can’t be shown.", false, false), (model.Rows[0].PictureText, model.Rows[0].HasMore, model.Rows[0].NeedsPicture));
        }
    }

    [Theory]
    [InlineData("the TOTAL is", "total", 4, 5)]
    [InlineData("one two three", "three one", 8, 5)]
    [InlineData("one two three", "zero \"two three\"", 4, 9)]
    public void The_words_are_marked(string text, string words, int start, int length) => Assert.Equal((start, length), ChatModel.Mark(text, words));

    [Fact]
    public void Long_text_begins_with_a_few_lines()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 50));
        var text = new StepText(Step(0, StepKind.Result, lines));
        Assert.Equal((string.Join("\n", Enumerable.Range(1, 8)) + "…", true), (text.Short, text.HasMore));
        Assert.False(new StepText(Step(0, StepKind.Reply, lines)).HasMore);
        Assert.Equal(599, new StepText(Step(0, StepKind.Command, new string('x', 599) + "😀")).Short.Length - 1);
    }

    [Fact]
    public void About_names_the_account_and_the_folder()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new("en-GB");
        try
        {
            var model = new ChatModel(new FakeBackend(), Made with { Title = " ", Branch = "main", Started = AppTests.Now.AddHours(-1) }, now: () => AppTests.Now);
            Assert.Equal(("Conversation without a title", @"Claude: Default · X:\shop · main · 14 May, 09:00 to 10:00"), (model.Title, model.About));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }
}
