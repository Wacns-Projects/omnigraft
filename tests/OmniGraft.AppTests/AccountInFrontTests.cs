using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The account whose window is in front, at the icon by the clock.
public sealed class AccountInFrontTests
{
    public AccountInFrontTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static async Task<(MainModel Model, FakeBackend Backend)> Loaded(Action<Settings>? choose = null)
    {
        var backend = new FakeBackend();
        choose?.Invoke(backend.LoadSettings());
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        await model.RefreshAsync();
        backend.AppWindows[7] = "work";
        backend.AppWindows[8] = "new";
        return (model, backend);
    }

    [Fact]
    public async Task Nothing_is_looked_at_until_it_is_chosen()
    {
        var (model, backend) = await Loaded();
        backend.InFront = (7, true);
        await model.LookInFrontAsync();
        Assert.Equal((0, null, ""), (backend.AskedInFront, model.InFront, model.InFrontText));
        Assert.Equal((false, ""), (new Settings().NameInFront, new Settings().TrayShows));
        // Without the icon there is nothing to say it at.
        model.NameInFront = true;
        // It looks at once, not only a second later.
        for (var i = 0; model.InFront is null; i++) { Assert.True(i < 2000); await Task.Delay(5); }
        model.ShowsTrayIcon = false;
        var asked = backend.AskedInFront;
        await model.LookInFrontAsync();
        Assert.Equal((asked, null, ""), (backend.AskedInFront, model.InFront, model.InFrontText));
    }

    [Fact]
    public async Task The_account_in_front_is_named_with_what_it_has_left_and_stays_the_last_one_afterwards()
    {
        var (model, backend) = await Loaded(s => s.NameInFront = true);
        var changes = 0;
        model.InFrontChanged += () => changes++;
        backend.InFront = (7, true);
        await model.LookInFrontAsync();
        var row = model.Rows.Single(r => r.Name == "work");
        Assert.Same(row, model.InFront);
        Assert.Equal($"In front: {row.TrayTextWithApp}", model.InFrontText);
        Assert.Contains("%", model.InFrontText);
        await model.LookInFrontAsync();
        Assert.Equal(1, changes);
        // The taskbar or a window of ours, on the way to the icon.
        backend.InFront = (0, true);
        await model.LookInFrontAsync();
        Assert.StartsWith("In front: ", model.InFrontText);
        // Any other program.
        backend.InFront = (99, true);
        await model.LookInFrontAsync();
        Assert.Equal($"Last in front: {row.TrayTextWithApp}", model.InFrontText);
        backend.InFront = (8, true);
        await model.LookInFrontAsync();
        Assert.Equal("new", model.InFront!.Name);
        // A look that fails changes nothing.
        backend.FrontProblem = new GraftException("Made up");
        backend.InFront = (7, true);
        await model.LookInFrontAsync();
        Assert.Equal("new", model.InFront!.Name);
        model.NameInFront = false;
        Assert.Equal("", model.InFrontText);
    }

    [Fact]
    public async Task The_icon_can_show_the_figure_of_the_account_in_front()
    {
        var (model, backend) = await Loaded(s => s.TrayShows = Settings.InFront);
        Assert.Contains(model.TrayChoices, c => c == new Choice<string>(Settings.InFront, "The account in front"));
        Assert.DoesNotContain(model.TrayChoices, c => c.Value == "An account that isn’t listed");
        // None was there yet.
        Assert.True(Assert.Single(model.TrayIcons).IsLogo);
        backend.InFront = (7, true);
        await model.LookInFrontAsync();
        var row = model.Rows.Single(r => r.Name == "work");
        Assert.Equal((row, Math.Floor(row.Usable!.Value)), (model.TrayIcons[0].Row, model.TrayIcons[0].Shown!.Value));
        // It doesn't jump back to the logo with every other program.
        backend.InFront = (99, true);
        await model.LookInFrontAsync();
        Assert.Same(row, model.TrayIcons[0].Row);
    }

    [Fact]
    public void The_text_at_the_icon_never_gets_longer_than_Windows_allows() =>
        Assert.InRange(Tray.Hint([], new string('x', 200), "", "In front: " + new string('y', 200)).Length, 1, 127);
}
