using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class PeopleTests
{
    public PeopleTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private readonly Clock clock = new();
    private readonly FakeBackend backend = new() { ChatGpts = { ["first"] = "own|YOU@EXAMPLE.COM", ["second"] = "team|YOU@EXAMPLE.COM" }, Left = 50 };

    private async Task<MainModel> Loaded()
    {
        var model = new MainModel(backend, () => clock.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        return model;
    }

    private static AccountRow Row(MainModel model, string name) => model.Rows.Single(r => r.Name == name);

    [Fact]
    public async Task Somebody_else_is_told_until_the_person_says_that_it_is_right()
    {
        var model = await Loaded();
        Assert.All(model.Rows, r => Assert.Equal("", r.StrangerText));
        // No address is written down.
        Assert.DoesNotContain("EXAMPLE", string.Concat(backend.People.Values.SelectMany(p => p.Marks.Values)));

        backend.ChatGpts["first"] = "other|ELSE@EXAMPLE.COM";
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshAsync();
        Assert.Equal(("Somebody else is signed in here than before.", ""), (Row(model, "first").StrangerText, Row(model, "second").StrangerText));
        Assert.Contains("Somebody else", Row(model, "first").Spoken);

        // Also after a restart.
        model = await Loaded();
        Assert.NotEqual("", Row(model, "first").StrangerText);
        model.KeepPeople(Row(model, "first"));
        Assert.Equal("", Row(model, "first").StrangerText);
        model = await Loaded();
        Assert.Equal("", Row(model, "first").StrangerText);
    }

    [Fact]
    public async Task It_is_over_when_the_first_one_signs_in_again()
    {
        await Loaded();
        backend.ChatGpts["first"] = "other|ELSE@EXAMPLE.COM";
        var model = await Loaded();
        Assert.NotEqual("", Row(model, "first").StrangerText);
        backend.ChatGpts["first"] = "own|YOU@EXAMPLE.COM";
        clock.Now += TimeSpan.FromMinutes(10);
        await model.RefreshAsync();
        Assert.Equal("", Row(model, "first").StrangerText);
    }

    [Fact]
    public async Task Entries_of_one_account_say_when_both_are_open()
    {
        backend.ChatGpts["second"] = backend.ChatGpts["first"];
        backend.Open.Add("first");
        var model = await Loaded();
        await model.PollAsync();
        Assert.Equal(("", ""), (Row(model, "first").TwinText, Row(model, "second").TwinText));
        backend.Open.Add("second");
        await model.PollAsync();
        Assert.Equal(("Also open now: “second”.", "Also open now: “first”."), (Row(model, "first").TwinText, Row(model, "second").TwinText));
    }

    private static AccountRow Of(Provider app, string name, SignIn signIn) => new(new() { Provider = app, Name = name, HomeDir = @"X:\" + name, DataDir = @"X:\" + name }, true) { SignIn = signIn };

    [Fact]
    public void The_same_address_is_named_for_apps_whose_limits_cant_be_joined()
    {
        AccountRow[] rows = [Of(Provider.Grok, "a", new(true, "you@example.com")), Of(Provider.Grok, "b", new(true, "You@example.com")), Of(Provider.Grok, "c", new(true, "else@example.com")), Of(Provider.Grok, "d", new(true, null))];
        Assert.Equal(["Signed in to the same account as “b”.", "Signed in to the same account as “a”.", "", ""], rows.Select(r => SameAccount.TwinText(r, rows)));
    }

    [Fact]
    public void Claude_Code_is_matched_by_the_file_beside_its_key()
    {
        static SignIn Code(string who, string key) => new(true, null) { Claude = new(null, new(null, key)), Accounts = new(SavedLogin.None, SavedLogin.Works) { Owner = new("you@example.com", null) { Who = who } } };
        AccountRow[] rows = [Of(Provider.Claude, "a", Code("you", "1")), Of(Provider.Claude, "b", Code("you", "2")), Of(Provider.Claude, "c", Code("else", "3"))];
        Assert.Equal(["Signed in to the same account as “b”.", "Signed in to the same account as “a”.", ""], rows.Select(r => SameAccount.TwinText(r, rows)));
        // Their limits stay apart.
        Assert.Single(SameAccount.Of(rows[0], rows));
    }
}
