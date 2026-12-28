using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class SecretsModelTests
{
    public SecretsModelTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly SecretKind GitHub = new("github", "GitHub token", "GitHub"), Password = new("password", "Password", "");
    private static Chat Chat(string id) => ChatModelTests.Made with { Id = id, File = $@"X:\{id}.jsonl", Title = "Chat " + id };
    internal static SecretHit Hit(string mark, string chat, SecretKind? kind = null, int times = 1) =>
        new(kind ?? GitHub, "abc••••••", mark, Chat(chat), "Chat " + chat, StepKind.Result, new($@"X:\{chat}.jsonl", 40, 0), AppTests.Now, times);
    private static SecretsModel Model(FakeBackend backend, params Chat[] chats) => new(backend, () => Task.FromResult(All(chats)), () => AppTests.Now, default);
    internal static AllChats All(IReadOnlyList<Chat> chats, int unreadable = 0, string missing = "") => new(chats, unreadable, () => missing);
    private static FakeBackend Finds(params SecretHit[] hits) => new() { FindingSecrets = (_, _, found, _, _) => { found(hits); return 0; } };

    [Fact]
    public async Task Nothing_is_read_before_the_person_asks()
    {
        await Task.Yield();
        var read = 0;
        var model = new SecretsModel(new FakeBackend { FindingSecrets = (_, _, _, _, _) => { read++; return 0; } }, () => { read++; return Task.FromResult(All([Chat("a")])); }, () => AppTests.Now, default);
        await Task.Delay(50);
        Assert.Equal((0, "", "_Look now"), (read, model.Status, model.LookText));
        await model.LookAsync();
        Assert.Equal(2, read);
        Assert.StartsWith("Nothing found. There may still be some", model.Status);
        Assert.Equal("_Look again", model.LookText);
    }

    [Fact]
    public async Task One_secret_is_a_group_of_the_conversations_that_have_it()
    {
        await Task.Yield();
        var model = Model(Finds(Hit("1", "a", times: 3), Hit("2", "b", Password), Hit("1", "c")), Chat("a"));
        await model.LookAsync();
        Assert.Equal(["Chat a", "Chat c", "Chat b"], model.Rows.Select(r => r.Title));
        Assert.Equal(["GitHub token: abc•••••• (in 2 conversations)", "", "Password: abc••••••"], model.Rows.Select(r => r.Heading));
        Assert.Equal([(true, false), (false, true), (true, true)], model.Rows.Select(r => (r.IsFirst, r.IsLast)));
        Assert.Contains("Output", model.Rows[0].Detail);
        Assert.EndsWith("3 times", model.Rows[0].Detail);
        Assert.Equal("2 keys and passwords found.", model.Status);
        Assert.Contains("from GitHub", model.Advice);
        model.Selected = model.Rows[2];
        Assert.Contains("where it comes from", model.Advice);
        // With little room it stands once under each secret, and not below the list too.
        model.AdvisesInList = true;
        Assert.Equal(("", true, "", true), (model.Advice, model.Rows[0].Advice.Contains("from GitHub"), model.Rows[1].Advice, model.Rows[2].Advice.Length > 0));
    }

    /// They are looked through several at once, so an older one can be ready first.
    [Fact]
    public async Task The_newest_conversation_of_a_secret_comes_first()
    {
        await Task.Yield();
        var model = Model(Finds(Hit("1", "old") with { At = AppTests.Now.AddDays(-2) }, Hit("1", "new"), Hit("1", "middle") with { At = AppTests.Now.AddDays(-1) }), Chat("a"));
        await model.LookAsync();
        Assert.Equal(["Chat new", "Chat middle", "Chat old"], model.Rows.Select(r => r.Title));
        Assert.Equal([true, false, false], model.Rows.Select(r => r.Heading.Length > 0));
        Assert.Same(model.Rows[0], model.Selected);
    }

    [Fact]
    public async Task What_is_found_comes_at_once_and_stays_after_a_stop()
    {
        await Task.Yield();
        var backend = new FakeBackend { FindingSecrets = (_, _, found, progress, cancel) => { found([Hit("1", "a")]); progress.Report(0.4); cancel.WaitHandle.WaitOne(); cancel.ThrowIfCancellationRequested(); return 0; } };
        var model = Model(backend, Chat("a"));
        var looking = model.LookAsync();
        for (var i = 0; model.Rows.Count == 0 && i < 1000; i++) await Task.Delay(5);
        Assert.Equal((true, "S_top", "Looking: 40%. 1 key or password found so far."), (model.IsLooking, model.LookText, model.Status));
        await model.LookOrStopAsync();
        await looking;
        Assert.Equal((false, 1, "Stopped at 40%. 1 key or password found so far."), (model.IsLooking, model.Rows.Count, model.Status));
    }

    [Fact]
    public async Task One_that_is_harmless_is_left_out_until_it_is_asked_for()
    {
        await Task.Yield();
        var backend = Finds(Hit("1", "a"), Hit("2", "b"));
        var model = Model(backend, Chat("a"));
        await model.LookAsync();
        model.MarkOrUnmark();
        Assert.Equal(["Chat b"], model.Rows.Select(r => r.Title));
        Assert.Equal(("1 key or password found.", true), (model.Status, model.HasHarmless));
        Assert.StartsWith("Marked", model.Answer);
        // Alt and the letter does what it says only if nothing else has that letter.
        Assert.Distinct(new[] { model.LookText, model.HarmlessText, model.MarkText, "_Open conversation" }.Select(t => char.ToLowerInvariant(t[t.IndexOf('_') + 1])));
        // The next search knows it.
        await model.LookAsync();
        Assert.Equal(["Chat b"], model.Rows.Select(r => r.Title));
        model.ShowsHarmless = true;
        Assert.Equal(["Chat a", "Chat b"], model.Rows.Select(r => r.Title));
        model.Selected = model.Rows[0];
        Assert.Equal("Not _harmless after all", model.MarkText);
        Assert.EndsWith("marked as harmless", model.Rows[0].Heading);
        model.MarkOrUnmark();
        Assert.False(model.HasHarmless);
        Assert.Empty(backend.HarmlessMarks.Harmless);
    }

    [Fact]
    public async Task When_the_marks_cant_be_read_all_is_shown_and_it_says_so()
    {
        await Task.Yield();
        var backend = Finds(Hit("1", "a"));
        backend.LoadingMarks = () => throw new GraftException("It can’t be read.");
        backend.Marking = () => throw new GraftException("It can’t be saved.");
        var model = Model(backend, Chat("a"));
        await model.LookAsync();
        Assert.Equal((1, "It can’t be read."), (model.Rows.Count, model.Problem));
        model.MarkOrUnmark();
        Assert.Equal((1, "It can’t be saved."), (model.Rows.Count, model.Answer));
    }

    [Fact]
    public async Task A_failure_and_unread_records_are_told()
    {
        await Task.Yield();
        var model = Model(new() { FindingSecrets = (_, _, _, _, _) => 2 }, Chat("a"));
        await model.LookAsync();
        Assert.Contains("2 files or folders couldn’t be read to the end.", model.Status);
        model = Model(new() { FindingSecrets = (_, _, _, _, _) => throw new InvalidOperationException("some text") }, Chat("a"));
        await model.LookAsync();
        Assert.Equal("The search couldn’t be finished.", model.Problem);
        Assert.StartsWith("Stopped", model.Status);
        model = Model(new());
        await model.LookAsync();
        Assert.Equal("There are no conversations to look through.", model.Status);
    }

    [Fact]
    public async Task What_the_list_left_out_is_told_with_the_result()
    {
        await Task.Yield();
        var all = All([Chat("a")], 2, "The folder of old PC can’t be found now.");
        var model = new SecretsModel(new FakeBackend { FindingSecrets = (_, _, _, _, _) => 1 }, () => Task.FromResult(all), () => AppTests.Now, default);
        await model.LookAsync();
        Assert.StartsWith("Nothing found. 3 files or folders couldn’t be read to the end. The folder of old PC can’t be found now. There may still be some", model.Status);
        all = All([], 0, "The folder of old PC can’t be found now.");
        await model.LookAsync();
        Assert.Equal("There are no conversations to look through. 1 file or folder couldn’t be read to the end. The folder of old PC can’t be found now.", model.Status);
    }

    [Fact]
    public async Task The_list_hands_over_every_app_and_what_it_couldnt_read()
    {
        await Task.Yield();
        var gone = new TokenPlace(Provider.Claude, "old PC", @"X:\gone").ToAccount();
        var backend = new FakeBackend { Conversations = { ["work"] = new([Chat("a")], Unreadable: 2) { LostCopies = 1 } } };
        var chats = new ChatsModel(backend, () => [new() { Provider = Provider.Claude, Name = "work", DataDir = @"X:\work", HomeDir = @"X:\work" }, gone], () => AppTests.Now, default);
        var all = await chats.AllAsync();
        // The search comes upon the other one by itself.
        Assert.Equal((1, 1, "work"), (all.Chats.Count, all.Unreadable, Assert.Single(all.Homes).Name));
        Assert.Contains("old PC", all.Missing());
        Assert.DoesNotContain("yet", all.Missing());
    }

    [Fact]
    public async Task Where_it_is_and_a_conversation_without_a_title_can_be_told()
    {
        await Task.Yield();
        var hit = Hit("1", "a") with { Title = "", Folder = @"C:\code\shop" };
        var model = Model(Finds(hit, Hit("2", "b") with { Title = "", Aside = "attached file" }, Hit("3", "c") with { Chat = Chat("c") with { Version = "older" } }, Hit("4", "d") with { Chat = Chat("d") with { Helper = new("d") } }), Chat("a"));
        await model.LookAsync();
        Assert.Equal(["Conversation in shop", "Conversation without a title"], model.Rows.Take(2).Select(r => r.Title));
        Assert.Equal(["Output", "Attached file", "Another version, output", "Helper agent, output"], model.Rows.Select(r => r.Detail.Split(" · ")[1]));
    }

    [Fact]
    public async Task A_file_without_a_conversation_is_shown_in_its_folder_and_a_link_is_told()
    {
        await Task.Yield();
        var backend = Finds(Hit("1", "a") with { Title = "", Folder = @"C:\code\notes", IsLoose = true });
        backend.LinksLeft = 1;
        var model = Model(backend, Chat("a"));
        await model.LookAsync();
        Assert.Equal("1 key or password found. 1 link to another folder wasn’t followed.", model.Status);
        Assert.Equal(("File in notes", "Show _file"), (model.Selected!.Title, model.OpenText));
        model.ShowFile(model.Selected);
        Assert.Equal([@"X:\a.jsonl"], backend.ShownFiles);
    }

    [Fact]
    public async Task Closing_ends_the_search_and_forgets_what_was_found()
    {
        await Task.Yield();
        var ended = new TaskCompletionSource();
        var model = Model(new() { FindingSecrets = (_, _, found, _, cancel) => { found([Hit("1", "a")]); cancel.WaitHandle.WaitOne(); ended.SetResult(); cancel.ThrowIfCancellationRequested(); return 0; } }, Chat("a"));
        var looking = model.LookAsync();
        for (var i = 0; model.Rows.Count == 0 && i < 1000; i++) await Task.Delay(5);
        model.Close();
        await ended.Task;
        await looking;
        Assert.Empty(model.Rows);
    }
}
