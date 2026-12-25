using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// The panel by the clock.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Panel_grouped_by_tag_is_grouped_by_app_while_names_are_hidden() => OnWindowThread(async () =>
    {
        var model = new MainModel(Four(), () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        model.PanelGrouping = PanelGrouping.Tag;
        Assert.Contains("#Berlin", PanelOf(model));
        model.HideNames = true;
        Assert.StartsWith("Claude: ", PanelOf(model));
        Assert.DoesNotContain("Berlin", PanelOf(model));
        Assert.Contains("while names are hidden", model.PanelNote);
        // The neutral name has the app in it, and “Default” hasn't.
        model.PanelGrouping = PanelGrouping.Nothing;
        Assert.All(model.PanelGroups[0].Rows, r => Assert.Equal(r.Name == "Default", r.PanelApp.Length > 0));
    });
}
