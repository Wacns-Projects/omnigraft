using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// What agents left running.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void What_agents_left_running_is_reached_from_the_page_and_shows_no_name() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var home = model.Rows.Single(r => r.RealName == Name).Account;
        backend.StillRunning.AddRange([LeftModelTests.One(1, home: home, folder: $@"C:\{Name}\{Name}") with { Title = $"Ask {Name}", Parts = [new(new(1, default), "node", $"{Name}.js"), new(new(3, default), "node", $"{Name}shop.js"), new(new(4, default), $"{Name}tool", "")] }, LeftModelTests.One(2, "It isn’t certain.", home)]);
        var page = (AgentsPage)window.Go(Place.Agents);
        await Until(window, () => page.LeftButton.IsVisible, "The line");
        await Settle(window);
        Assert.StartsWith("2 programs still run", page.LeftText.Text);

        var left = ((AgentsModel)page.DataContext).Left;
        var dialog = Placed(new LeftDialog(model, left) { Owner = window });
        await Settle(dialog);
        Assert.NotEmpty(Leaks(Words(dialog)));
        Assert.True(dialog.CloseButton.IsKeyboardFocused || !dialog.IsActive);
        // A reason stands where the other one has its button.
        var buttons = Inside<Button>(dialog).Where(b => b.IsVisible && b != dialog.CloseButton && Equals(b.Content, "Stop…")).ToList();
        Assert.Single(buttons);
        var asked = "";
        left.Confirm = text => { asked = text; return true; };
        model.HideNames = true;
        await Settle(dialog);
        Assert.True(dialog.IsVisible);
        AssertHidden(dialog, "what is left");
        // Also inside a longer word, which Leaks lets pass.
        void AssertNowhere(params string[] more) => Assert.DoesNotContain(Words(dialog).Concat(more), w => w.Contains(Name, StringComparison.OrdinalIgnoreCase));
        AssertNowhere();
        await dialog.StopAsync(left.Sure[0]);
        await Settle(dialog);
        Assert.Empty(Leaks([asked]));
        AssertHidden(dialog, "what was stopped");
        AssertNowhere(asked);
        Assert.Contains("3 programs end", asked);
        Assert.Contains(Words(dialog), w => w.Contains("They were stopped."));
        backend.StillRunning.Add(LeftModelTests.One(5, home: home));
        backend.StoppingLeft = _ => new(LeftEnd.Partly, Still: [new(default, Name, ""), new(default, "node", $"{Name}shop.js")]);
        await left.LookAsync();
        await dialog.StopAsync(left.Sure.Single(r => r.CanStop));
        await Settle(dialog);
        AssertHidden(dialog, "what still runs");
        AssertNowhere(asked);
        Assert.Contains(Words(dialog), w => w.Contains("Still running: "));
        dialog.Close();
        window.Close();
    });
}
