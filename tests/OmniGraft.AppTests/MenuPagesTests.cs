using System.IO;
using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class MenuPagesTests
{
    private static string Menu(Settings its) => string.Join(",", MenuPages.InMenu(its));

    [Fact]
    public void Accounts_and_Settings_stay_and_a_page_that_is_off_is_nowhere()
    {
        var its = new Settings { HiddenPages = ["Accounts", "Settings", "Usage", "Agents"] };
        Assert.Equal("Accounts,Conversations,Subscriptions,Tools,Projects,Settings", Menu(its));
        Assert.Equal([Place.Usage, Place.Agents], MenuPages.LeftOut(its));
        its.ShowConversations = false;
        Assert.Equal("Accounts,Subscriptions,Tools,Projects,Settings", Menu(its));
        Assert.Equal([Place.Usage], MenuPages.LeftOut(its));
    }

    [Fact]
    public void The_order_keeps_every_page_whatever_the_file_knows()
    {
        // Agents and Usage are new to this file, and Nowhere is of a version to come.
        var its = new Settings { PageOrder = ["Settings", "Nowhere", "Conversations", "Accounts", "Subscriptions"] };
        Assert.Equal("Settings,Conversations,Agents,Accounts,Usage,Subscriptions,Tools,Projects", Menu(its));
        MenuPages.Move(its, Place.Settings, Place.Subscriptions, after: true);
        Assert.Equal("Conversations,Agents,Accounts,Usage,Subscriptions,Settings,Tools,Projects", Menu(its));
        MenuPages.Move(its, Place.Settings, Place.Agents, after: false);
        Assert.Equal("Conversations,Settings,Agents,Accounts,Usage,Subscriptions,Tools,Projects", Menu(its));
        // Its own place, for when that version is back.
        Assert.Equal("Nowhere,Conversations,Settings,Agents,Accounts,Usage,Subscriptions,Tools,Projects", string.Join(",", its.PageOrder));
        // A number would be read as a page too.
        Assert.Equal(Enum.GetValues<Place>(), MenuPages.InMenu(new Settings { PageOrder = ["3", "agents"] }));
    }

    [Fact]
    public void The_menu_and_the_panel_come_back_and_a_bad_file_costs_only_itself()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            void Write(string text) => File.WriteAllText(Path.Combine(folder, "settings.json"), text);
            Write("""{ "AlertBelow": 20 }""");
            var old = Settings.Load(folder);
            Assert.Equal((Enum.GetValues<Place>().Length, PanelGrouping.App, PanelSize.Roomy), (MenuPages.InMenu(old).Count, old.PanelGrouping, old.PanelSize));
            Write("""{ "AlertBelow": 20, "PageOrder": null, "HiddenPages": ["Usage", null, "", "Usage"], "PanelGrouping": 9, "PanelSize": "Huge" }""");
            var bad = Settings.Load(folder);
            Assert.Equal((20, PanelGrouping.App, PanelSize.Roomy), (bad.AlertBelow, bad.PanelGrouping, bad.PanelSize));
            Assert.Empty(bad.PageOrder);
            Assert.Equal(["Usage"], bad.HiddenPages);
            MenuPages.Move(bad, Place.Agents, Place.Accounts, after: true);
            (bad.PanelGrouping, bad.PanelSize) = (PanelGrouping.Tag, PanelSize.Compact);
            bad.Save(folder);
            var saved = Settings.Load(folder);
            Assert.Equal(("Accounts,Agents,Conversations,Subscriptions,Tools,Projects,Settings", PanelGrouping.Tag, PanelSize.Compact), (Menu(saved), saved.PanelGrouping, saved.PanelSize));
        }
        finally { Directory.Delete(folder, true); }
    }
}
