using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class PlacesTests : IDisposable
{
    public PlacesTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly string root = Path.Combine(Path.GetTempPath(), "og-places-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    internal static string Made(string root, string name)
    {
        var folder = Path.Combine(root, name, ".claude");
        Directory.CreateDirectory(Path.Combine(folder, "projects", "p"));
        File.WriteAllText(Path.Combine(folder, "projects", "p", "a.jsonl"), "{}");
        return folder;
    }

    private static TokenUse Used(long output) => new(AppTests.Now, "claude-opus-5-6", @"C:\work\shop", "a", 0, 0, 0, 0, output);

    private static async Task<(MainModel Main, TokensModel Model, FakeBackend Backend)> Loaded(TokenChoices? choices = null)
    {
        var backend = new FakeBackend { Choices = choices ?? new() };
        backend.Tokens["work"] = [Used(1000)];
        backend.Tokens["attic"] = [Used(2000)];
        var main = new MainModel(backend, () => AppTests.Now);
        await main.LoadAsync();
        var model = main.Tokens();
        await model.CountAsync();
        return (main, model, backend);
    }

    private static async Task Counted(TokensModel model) { for (var i = 0; !model.CanCount; i++) { Assert.True(i < 1000); await Task.Delay(5); } }

    [Fact]
    public async Task An_added_folder_is_counted_renamed_and_removed_with_its_counts()
    {
        var (_, model, backend) = await Loaded();
        Assert.Equal("1 K", model.Total);
        var folder = Made(root, "Attic");
        var (added, problem) = await model.AddPlaceAsync(folder);
        Assert.Equal(("", "attic"), (problem, added?.Name));
        await Counted(model);
        Assert.Equal("3 K", model.Total);
        Assert.Contains(model.AccountChoices, c => c.Value == "Claude: attic (added folder)");
        // It has no plan to compare with, and can't be chosen for one.
        Assert.DoesNotContain("attic", model.PlansNote);
        Assert.Contains("counted already", (await model.AddPlaceAsync(folder)).Problem);
        Assert.StartsWith("Only folders on this PC", (await model.AddPlaceAsync(@"\\server.example.com\share\.claude")).Problem);

        Assert.NotEqual("", model.RenamePlace(added!, "work"));
        Assert.Equal("", model.RenamePlace(added!, "cellar"));
        Assert.Contains(model.AccountChoices, c => c.Value == "Claude: cellar (added folder)");
        Assert.Equal("", await model.RemovePlaceAsync(added!));
        Assert.Equal(("1 K", 1), (model.Total, backend.Forgotten.Count));
        Assert.Empty(backend.Choices.Places);
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public async Task Each_new_name_is_answered_though_the_answer_is_the_same()
    {
        var folder = Made(root, "Attic");
        var (_, model, backend) = await Loaded(new() { Places = [new(Provider.Claude, "attic", folder)] });
        var line = new PlaceLine(backend.Choices.Places[0], model);
        var answers = new List<string>();
        line.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PlaceLine.Answer) && line.Answer.Length > 0) answers.Add(line.Answer); };
        foreach (var name in new[] { "cellar", "loft", "work", "work" }) line.Name = name;
        Assert.Equal(["Saved.", "Saved."], answers.Take(2));
        Assert.Equal(4, answers.Count);
        Assert.Equal("loft", backend.Choices.Places[0].Name);
    }

    [Fact]
    public async Task Chats_of_a_command_without_its_desktop_app_count_too()
    {
        var backend = new FakeBackend { Choices = new() { Budget = new(80, "USD") } };
        backend.Chats.Add(Provider.ChatGpt);
        backend.Tokens["default"] = [Used(2_000_000)];
        var (main, told) = (new MainModel(backend, () => AppTests.Now), new List<string>());
        main.Alert += (title, text) => told.Add(text);
        await main.LoadAsync();
        Assert.DoesNotContain(main.AllRows, r => r.Account.Provider == Provider.ChatGpt);
        var model = main.Tokens();
        await model.CountAsync();
        Assert.Contains(model.AccountChoices, c => c.Value == "ChatGPT: Default");
        Assert.DoesNotContain(model.AccountChoices, c => c.Value.StartsWith("Antigravity"));
        // The Claude one and this one, which the budget adds up as well.
        Assert.Equal("4 M", model.Total);
        await main.WatchBudgetAsync();
        Assert.StartsWith("$80.00 of $80.00", Assert.Single(told));
        // Its plan can be chosen, or the window would ask for what can't be done.
        Assert.Contains(main.Payable, a => a.Name == "ChatGPT default account");
        // Without chats, it is only in the way.
        backend.Chats.Clear();
        await main.LoadAsync();
        await model.CountAsync();
        Assert.DoesNotContain(model.AccountChoices, c => c.Value.StartsWith("ChatGPT"));
    }

    [Fact]
    public async Task A_folder_added_during_a_count_is_counted_after_it()
    {
        var (_, model, backend) = await Loaded();
        var adding = Task.CompletedTask;
        using var added = new ManualResetEventSlim();
        backend.Counting = a =>
        {
            if (a.Name != "work" || !adding.IsCompleted || added.IsSet) return;
            adding = model.AddPlaceAsync(Made(root, "Attic"));
            adding.Wait(TimeSpan.FromSeconds(30));
            added.Set();
        };
        await model.CountAsync();
        await adding;
        Assert.Contains("attic", backend.Counts);
        await model.LookAtChoicesAsync();
        Assert.Equal("3 K", model.Total);
    }

    [Fact]
    public async Task A_folder_that_is_gone_keeps_its_counts_and_is_named()
    {
        var place = new TokenPlace(Provider.Claude, "attic", Path.Combine(root, "Attic", ".claude"));
        var (_, model, backend) = await Loaded(new() { Places = [place] });
        Assert.Equal("The folder of Claude: attic (added folder) can’t be found now, so the last counts are shown.", model.Problem);
        Assert.StartsWith("The folder can’t be found now.", await model.PlaceStateAsync(place));
        // This name is on no PC, so nothing is asked for it.
        Assert.Equal("Linux (og-none) isn’t running, or the folder can’t be found in it. Its last counts are still shown.", await model.PlaceStateAsync(new(Provider.Claude, "me", @"\\wsl$\og-none\home\me\.claude")));
        // Starting over could not count it again.
        await model.CountAsync(again: true);
        Assert.DoesNotContain("attic", backend.Forgotten);
        Assert.Contains("work", backend.Forgotten);
        // Nor does a file that can't be read take it away.
        backend.Forgotten.Clear();
        backend.Counting = a => { if (a.Name == "attic") { backend.ChoicesProblem = new GraftException("no"); model.LookAtChoicesAsync().Wait(); } };
        await model.CountAsync();
        Assert.Empty(backend.Forgotten);
    }

    [Fact]
    public async Task The_budget_counts_added_folders_but_not_one_that_was_removed_meanwhile()
    {
        var folder = Made(root, "Attic");
        var clock = new Clock();
        var backend = new FakeBackend { Choices = new() { Budget = new(80, "USD"), Places = [new(Provider.Claude, "attic", folder)] } };
        backend.Tokens["attic"] = [Used(4_000_000)];
        var (main, told) = (new MainModel(backend, () => clock.Now), new List<string>());
        main.Alert += (title, _) => told.Add(title);
        await main.LoadAsync();
        var whole = backend.Choices;
        backend.Counting = a => { if (a.Name == "attic") backend.Choices = backend.Choices with { Places = [] }; };
        await main.WatchBudgetAsync();
        Assert.Contains("attic", backend.Counts);
        Assert.Empty(told);
        (backend.Counting, backend.Choices) = (null, whole);
        clock.Now += TimeSpan.FromHours(1);
        await main.WatchBudgetAsync();
        Assert.Single(told);
    }
}
