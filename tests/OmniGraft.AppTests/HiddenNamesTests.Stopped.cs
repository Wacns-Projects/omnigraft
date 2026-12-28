using System.Windows.Controls;
using OmniGraft.App;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// Sessions that stopped in the middle.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Stopped_sessions_are_reached_from_the_page_and_show_no_name() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var home = model.Rows.Single(r => r.RealName == Name).Account;
        backend.CutOff.AddRange([StoppedModelTests.One(1, home: home, title: $"Ask {Name}", folder: $@"C:\{Name}\{Name}"), StoppedModelTests.One(2, $@"C:\{Name} isn’t there any more.", home: home, title: Name)]);
        var page = (AgentsPage)window.Go(Place.Agents);
        await Until(window, () => page.StoppedButton.IsVisible, "The line");
        await Settle(window);
        Assert.StartsWith("2 sessions stopped", page.StoppedText.Text);

        var stopped = ((AgentsModel)page.DataContext).Stopped;
        var dialog = Placed(new StoppedDialog(model, stopped) { Owner = window });
        await Settle(dialog);
        Assert.NotEmpty(Leaks(Words(dialog)));
        // A reason stands where the other one has its box.
        Assert.Single(Inside<CheckBox>(dialog), b => b.IsVisible);
        Assert.False(dialog.ContinueButton.IsEnabled);
        // The reason came while the names could be seen.
        stopped.ChooseAll();
        backend.Continuing = _ => $@"C:\{Name} isn’t there any more.";
        await dialog.ContinueAsync();
        await Settle(dialog);
        Assert.Contains(Name, stopped.Rows[0].Answer);
        model.HideNames = true;
        await Settle(dialog);
        Assert.True(dialog.IsVisible);
        AssertHidden(dialog, "stopped sessions");
        Assert.DoesNotContain(Name, stopped.Rows[0].Answer);
        stopped.ChooseAll();
        backend.Continuing = _ => $"{Name} is open.";
        await dialog.ContinueAsync();
        await Settle(dialog);
        AssertHidden(dialog, "why one wasn't opened");
        Assert.Equal("0 of 1 were opened.", dialog.SaidText.Text);
        Assert.Empty(backend.Continued);
        dialog.Close();
        window.Close();
    });
}
