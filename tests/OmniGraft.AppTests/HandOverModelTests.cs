using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Continuing a conversation in another app: what is shown first, and what happens in which order.
public sealed class HandOverModelTests
{
    public HandOverModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly Account Work = new() { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work", HomeDir = @"X:\work-home" };
    private static readonly Chat Made = new(Account.Default(Provider.Grok), "1", @"X:\1.jsonl", "Private title", @"X:\shop", AppTests.Now);
    private readonly FakeBackend backend = new();
    private readonly List<string> copied = [];

    private static ChatStep Step(int number, StepKind kind, string text) => new(kind, null, "", text, new(Made.File, number, 0));
    private static List<ChatStep> Steps(int prompts) => [.. Enumerable.Range(0, prompts).SelectMany(i => new[] { Step(i * 3, StepKind.Prompt, $"Question {i}."), Step(i * 3 + 1, StepKind.Command, "npm test"), Step(i * 3 + 2, StepKind.Reply, $"Answer {i}.") })];

    private async Task<HandOverModel> Open(List<ChatStep>? steps = null, Chat? chat = null, params Account[] others)
    {
        backend.OnlyThese = [Account.Default(Provider.Grok), .. others.Length > 0 ? others : [Work]];
        backend.Reading = _ => new(steps ?? Steps(2), false);
        var reader = new ChatModel(backend, chat ?? Made, now: () => AppTests.Now);
        Assert.False(reader.CanHandOver);
        await reader.ReadAsync();
        Assert.True(reader.CanHandOver);
        var model = reader.HandOver();
        await model.LoadAsync();
        await model.Looking;
        return model;
    }

    [Fact]
    public async Task What_is_shown_is_what_is_handed_over_and_nothing_happens_before()
    {
        var model = await Open();
        Assert.Equal(("Claude account work", @"X:\shop", "", ""), (model.Target!.Name, model.FolderText, model.FolderProblem, model.State));
        Assert.Equal(["2 commands with their results", "Open tasks, tools, permissions and memory of Grok"], model.Lost);
        Assert.StartsWith("About ", model.Size);
        Assert.Contains("> Question 1.", model.Preview);
        Assert.True(model.CanHandOver);
        Assert.Empty(backend.HandedOver);
        Assert.Empty(backend.OpenedTerminals);
        var (text, message) = (model.Preview, model.Message);
        await model.HandOverAsync(copied.Add);
        var (folder, name, its) = Assert.Single(backend.HandedOver);
        Assert.Equal((@"X:\shop", text), (folder, its));
        Assert.Equal(HandOver.Message(Provider.Grok, name), message);
        Assert.Equal([message], copied);
        // The terminal gets the account and the folder, and no word of the conversation.
        Assert.Equal([("work", (string?)@"X:\shop")], backend.OpenedTerminals);
        Assert.DoesNotContain("Private", text + message + name);
        Assert.Equal("A terminal of Claude account work opens. When it is ready, paste the message with Ctrl+V and press Enter. The other app gets nothing before that.", model.Answer);
        // A second press would open a second one.
        Assert.False(model.CanHandOver);
        await model.HandOverAsync(copied.Add);
        Assert.Single(backend.OpenedTerminals);
        model.CopyAgain(copied.Add);
        Assert.Equal([message, message], copied);
    }

    [Fact]
    public async Task Each_failure_says_what_is_done_already_and_a_second_try_goes_on()
    {
        var model = await Open();
        backend.HandOverProblem = new GraftException("That folder is full.");
        await model.HandOverAsync(copied.Add);
        Assert.Equal("Nothing was handed over. That folder is full.", model.Answer);
        Assert.Empty(copied);
        backend.HandOverProblem = null;
        await model.HandOverAsync(_ => throw new InvalidOperationException());
        Assert.StartsWith("The record is saved, but the message couldn’t be copied.", model.Answer);
        Assert.Empty(backend.OpenedTerminals);
        backend.TerminalProblem = new GraftException("No terminal here.");
        await model.HandOverAsync(copied.Add);
        Assert.Equal("The record is saved and the message is copied, but no terminal was opened. No terminal here.", model.Answer);
        backend.TerminalProblem = null;
        await model.HandOverAsync(copied.Add);
        Assert.True(model.IsDone);
        Assert.Single(backend.HandedOver);
        Assert.Single(backend.OpenedTerminals);
    }

    [Fact]
    public async Task Fewer_prompts_can_go_along()
    {
        var model = await Open(Steps(30));
        Assert.Equal(["The whole conversation", "The last 20 prompts and what followed", "The last 5 prompts and what followed"], model.Amounts.Select(a => a.Text));
        model.Amount = model.Amounts[2];
        await model.Looking;
        Assert.DoesNotContain("Question 24.", model.Preview);
        Assert.Contains("> Question 25.", model.Preview);
        Assert.Equal("25 earlier prompts with their replies", model.Lost[0]);
        Assert.Contains("25 earlier messages of the person are left out", model.Preview);
        Assert.Equal(["The whole conversation"], (await Open(Steps(5))).Amounts.Select(a => a.Text));
    }

    [Fact]
    public async Task Another_choice_after_it_was_handed_over_makes_another_file()
    {
        var model = await Open(Steps(30));
        await model.HandOverAsync(copied.Add);
        model.Amount = model.Amounts[2];
        await model.Looking;
        Assert.Equal((false, ""), (model.IsDone, model.Answer));
        await model.HandOverAsync(copied.Add);
        await model.UseFolderAsync(@"X:\other");
        await model.Looking;
        await model.HandOverAsync(copied.Add);
        Assert.Equal([@"X:\shop", @"X:\shop", @"X:\other"], backend.HandedOver.Select(h => h.Folder));
        Assert.Equal(3, backend.HandedOver.Select(h => h.Name).Distinct().Count());
        // The fuller ones are still where the other app works.
        var paths = backend.HandedOver.Select(h => $@"{h.Folder}\.handed-over\{h.Name}").ToList();
        Assert.Equal($"2 earlier records are still there: {paths[0]}, {paths[1]}. Delete them if the other app shouldn’t find them.", model.LeftText);
    }

    [Fact]
    public async Task A_long_one_is_handed_over_whole_and_warned_about()
    {
        var model = await Open([Step(0, StepKind.Prompt, new string('a', 500_000) + "the end")]);
        Assert.StartsWith("This is a lot.", model.Caution);
        Assert.Equal((ChatModel.LongestShown, "Only the beginning is shown here. The rest goes along too."), (model.Preview.Length, model.PreviewText));
        await model.HandOverAsync(copied.Add);
        Assert.Contains("the end\n", backend.HandedOver[0].Text);
        Assert.Equal("", (await Open()).Caution);
    }

    /// The reader keeps only the beginning of a long text.
    [Fact]
    public async Task What_was_cut_is_read_again_and_what_is_gone_is_said()
    {
        List<ChatStep> steps = [Step(0, StepKind.Prompt, "Short") with { IsCut = true }, Step(1, StepKind.Reply, "Half") with { IsCut = true }];
        backend.StillThere = _ => [Step(0, StepKind.Prompt, "Short and the rest")];
        var model = await Open(steps);
        Assert.Contains("> Short and the rest\n", model.Preview);
        Assert.Contains("> Half…\n", model.Preview);
        Assert.Contains("The end of 1 long text, which isn’t on this PC any more", model.Lost);
    }

    [Fact]
    public async Task Secrets_are_warned_about_before_the_button_can_be_pressed()
    {
        using var goOn = new ManualResetEventSlim(true);
        backend.Secrets = steps => { goOn.Wait(TimeSpan.FromSeconds(20)); return steps.Count; };
        var model = await Open(Steps(30));
        Assert.Equal("OmniGraft found what looks like 60 keys or passwords in it.", model.SecretsText);
        goOn.Reset();
        model.Amount = model.Amounts[1];
        Assert.Equal(("", false), (model.SecretsText, model.CanHandOver));
        goOn.Set();
        await model.Looking;
        Assert.Equal(("OmniGraft found what looks like 40 keys or passwords in it.", true), (model.SecretsText, model.CanHandOver));
    }

    /// What the search for secrets finds, but for what the person called harmless there.
    [Fact]
    public void Keys_are_counted_by_the_search_for_secrets()
    {
        // Made up, and put together here so that no search takes this file for a leak.
        string Token(char last) => "gh" + "p_" + string.Concat(Enumerable.Range(0, 35).Select(i => (char)(i * 7 % 26 + (i % 3 == 0 ? 'A' : 'a')))) + last;
        var (one, two) = (Token('1'), Token('2'));
        List<ChatStep> steps = [Step(0, StepKind.Prompt, $"Use {one} here."), Step(1, StepKind.Reply, $"I used {one} and {two} there."), Step(2, StepKind.Reply, "Done.")];
        var marks = SecretMarks.New();
        Assert.Equal(2, LiveBackend.SecretsIn(Made, steps, marks));
        Assert.Equal(1, LiveBackend.SecretsIn(Made, steps, marks.With(SecretSearch.In(Made, steps, marks)[0].Mark, true)));
        Assert.Equal(0, LiveBackend.SecretsIn(Made, [steps[2]], marks));
    }

    [Fact]
    public async Task Only_accounts_of_other_apps_that_can_be_opened_are_offered()
    {
        Account[] all = [Work, Account.Default(Provider.ChatGpt), new() { Provider = Provider.Grok, Name = "same", DataDir = "x", HomeDir = "x" }, new() { Provider = Provider.ChatGpt, Name = "read", DataDir = "y", HomeDir = "y", LimitsOnly = true },
            new() { Provider = Provider.Claude, Name = "export", DataDir = "z", HomeDir = "z", IsExport = true }];
        backend.HasChatGpt = true;
        var model = await Open(null, null, all);
        Assert.Equal(["Claude account work", "ChatGPT default account"], model.Targets.Select(t => t.Name));
        // With several, the person says which.
        Assert.Null(model.Target);
        Assert.Equal(("Choose the account that goes on with it.", false), (model.TargetsText, model.CanHandOver));
        model.Target = model.Targets[1];
        Assert.Equal(("", true), (model.TargetsText, model.CanHandOver));
        var none = await Open(null, null, Account.Default(Provider.Grok));
        Assert.Equal(("There is no account of another app yet. Add one under Accounts first.", false), (none.TargetsText, none.CanHandOver));
    }

    [Theory]
    [InlineData("", "The conversation names no folder. Choose the one in which the work goes on.")]
    [InlineData(@"X:\gone", @"X:\gone isn’t there any more.")]
    [InlineData("/home/me/shop", "/home/me/shop isn’t on a drive of this PC. Choose the folder in which the work goes on.")]
    public async Task Without_a_folder_one_has_to_be_chosen(string folder, string problem)
    {
        var model = await Open(null, Made with { Folder = folder });
        Assert.Equal((problem, false), (model.FolderProblem, model.CanHandOver));
        await model.UseFolderAsync(@"X:\shop");
        Assert.Equal(("", true), (model.FolderProblem, model.CanHandOver));
    }

    [Fact]
    public async Task Another_account_can_be_chosen_after_the_first_was_opened()
    {
        var model = await Open(null, null, Work, Work with { Name = "home" });
        model.Target = model.Targets[0];
        await model.HandOverAsync(copied.Add);
        Assert.Equal((true, false), (model.IsDone, model.CanHandOver));
        model.Target = model.Targets[1];
        Assert.Equal((false, "", true, ""), (model.IsDone, model.Answer, model.CanHandOver, model.LeftText));
        await model.HandOverAsync(copied.Add);
        // The record is the same for both.
        Assert.Single(backend.HandedOver);
        Assert.Equal(["work", "home"], backend.OpenedTerminals.Select(t => t.Item1));
    }

    [Fact]
    public async Task A_missing_command_is_said_before_anything_is_written()
    {
        backend.MissingCommands[Provider.Claude] = "The 'claude' command isn't installed.";
        var model = await Open();
        Assert.Equal(("The 'claude' command isn't installed.", false), (model.TargetsText, model.CanHandOver));
        // Removed while the window was open.
        backend.MissingCommands.Clear();
        model = await Open();
        backend.MissingCommands[Provider.Claude] = "The 'claude' command isn't installed.";
        await model.HandOverAsync(copied.Add);
        Assert.Equal("Nothing was handed over. The 'claude' command isn't installed.", model.Answer);
        Assert.Empty(backend.HandedOver);
        Assert.Empty(copied);
    }

    /// A terminal needs only the command.
    [Fact]
    public async Task An_apps_own_account_is_offered_with_its_app_or_its_command()
    {
        Assert.False(backend.Installed(Provider.ChatGpt));
        Assert.Single((await Open(null, null, Account.Default(Provider.ChatGpt))).Targets);
        backend.MissingCommands[Provider.ChatGpt] = "Missing.";
        Assert.Empty((await Open(null, null, Account.Default(Provider.ChatGpt))).Targets);
        backend.HasChatGpt = true;
        Assert.Equal("Missing.", (await Open(null, null, Account.Default(Provider.ChatGpt))).TargetsText);
    }

    [Fact]
    public async Task An_account_that_may_work_without_asking_is_warned_about()
    {
        backend.Starts["loose"] = new() { Options = "--dangerously-skip-permissions" };
        var model = await Open(null, null, Work, Work with { Name = "loose" });
        model.Target = model.Targets[0];
        Assert.Equal("", model.StartCaution);
        model.Target = model.Targets[1];
        Assert.Equal("This account starts with options that can let it run commands without asking you. The record can repeat words from web pages that ask for something.", model.StartCaution);
        Assert.True(model.CanHandOver);
    }

    [Fact]
    public async Task Nothing_is_handed_over_while_another_folder_is_looked_at()
    {
        var model = await Open();
        using var goOn = new ManualResetEventSlim();
        backend.LookingAtFolder = () => goOn.Wait(TimeSpan.FromSeconds(20));
        var look = model.UseFolderAsync(@"X:\other");
        Assert.False(model.CanHandOver);
        await model.HandOverAsync(copied.Add);
        Assert.Empty(backend.HandedOver);
        goOn.Set();
        await look;
        backend.LookingAtFolder = null;
        Assert.True(model.CanHandOver);
        // One that is chosen in the middle of the work changes nothing.
        Task late = Task.CompletedTask;
        await model.HandOverAsync(_ => late = model.UseFolderAsync(@"X:\late"));
        await late;
        Assert.Equal((@"X:\other", true), (model.FolderText, model.IsDone));
        Assert.Equal((@"X:\other", model.Message), (backend.HandedOver.Single().Folder, HandOver.Message(Provider.Grok, backend.HandedOver.Single().Name)));
    }

    /// An agent's own copy, removed after its work.
    [Fact]
    public async Task The_project_takes_the_place_of_a_copy_that_is_gone()
    {
        var model = await Open(null, Made with { Folder = @"X:\shop\.claude\worktrees\gone" });
        Assert.Equal((@"X:\shop", "", true), (model.FolderText, model.FolderProblem, model.CanHandOver));
        Assert.Equal(@"X:\shop\.claude\worktrees\fix", (await Open(null, Made with { Folder = @"X:\shop\.claude\worktrees\fix" })).FolderText);
    }

    [Fact]
    public async Task A_command_that_was_typed_goes_along_as_the_persons_words()
    {
        var model = await Open([Step(0, StepKind.Note, "/feature add a login page") with { Name = ChatStep.Typed }, Step(1, StepKind.Reply, "Done."), Step(2, StepKind.Note, "Shortened") with { Name = "Other" }]);
        Assert.Contains("## The person\n\n> /feature add a login page\n", model.Preview);
        Assert.Contains("1 note that the app added", model.Lost);
        var many = await Open([.. Enumerable.Range(0, 6).Select(i => Step(i, StepKind.Note, $"/do {i}") with { Name = ChatStep.Typed })]);
        Assert.Equal(["The whole conversation", "The last 5 prompts and what followed"], many.Amounts.Select(a => a.Text));
    }

    /// What was replaced later doesn't go along.
    [Fact]
    public async Task Only_the_latest_version_is_handed_over()
    {
        var model = await Open([Step(0, StepKind.Prompt, "First try") with { After = "a" }, Step(1, StepKind.Reply, "Old answer"), Step(2, StepKind.Prompt, "Second try") with { After = "a" }, Step(3, StepKind.Reply, "New answer")]);
        Assert.DoesNotContain("Old answer", model.Preview);
        Assert.Contains("> Second try", model.Preview);
        Assert.Contains("2 steps that are only in other versions", model.Lost);
    }

    [Fact]
    public async Task The_work_of_a_helper_agent_is_not_handed_over()
    {
        backend.Reading = _ => new(Steps(1), false);
        var reader = new ChatModel(backend, Made with { Helper = new("h") }, now: () => AppTests.Now);
        await reader.ReadAsync();
        Assert.False(reader.CanHandOver);
    }
}
