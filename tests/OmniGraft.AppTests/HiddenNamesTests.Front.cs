using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.App;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// The account in front, at the icon by the clock.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public async Task A_message_to_a_service_has_neutral_names()
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        HiddenNames.Follow(model);
        var row = model.Rows.Single(r => r.Name == "work");
        var notice = new HeldNotice(AppTests.Now, "Claude usage is low", "work: 5-hour limit, 9% left.", App: row.Account.Provider, Name: "work", Key: MainModel.Key(row.Account));
        Assert.StartsWith("work: ", model.MessageOf([notice]).Text);
        model.HideNames = true;
        Assert.Matches(@"^Claude \d: 5-hour", model.MessageOf([notice]).Text);
        Assert.Equal("Claude 1", model.MessageExample.Text.Split(':')[0]);
    }

    [Fact]
    public async Task The_account_in_front_is_named_like_everywhere_else()
    {
        var backend = new FakeBackend { InFront = (7, true) };
        backend.AppWindows[7] = "work";
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        HiddenNames.Follow(model);
        model.NameInFront = true;
        for (var i = 0; model.InFront is null; i++) { Assert.True(i < 2000); await Task.Delay(5); }
        Assert.Contains("work", model.InFrontText);
        model.HideNames = true;
        Assert.DoesNotContain("work", model.InFrontText);
        Assert.Matches(@"^In front: Claude \d", model.InFrontText);
    }

    [Fact]
    public void Widgets_on_the_desktop_hide_names_at_once() => OnWindowThread(async () =>
    {
        var model = await AtEdge();
        HiddenNames.Follow(model);
        var row = model.Rows.First(r => r.Name == "work" && r.AllLimits.Count > 0);
        var (key, limit) = (MainModel.Key(row.Account), row.Chosen[0].Limit.Name);
        model.DeskWidgets = [new("1", WidgetKind.Accounts), new("2", WidgetKind.Limits, key), new("3", WidgetKind.Figure, key, limit), new("4", WidgetKind.Past, key, limit)];
        await WithWidgets(model, async all =>
        {
            Assert.Equal(4, all.Count);
            string Words(WidgetWindow window) => string.Join('|', Inside<TextBlock>(window).SelectMany(t => new[] { t.Text, $"{t.ToolTip}" }).Append(AutomationProperties.GetName(window)));
            Assert.All(all, w => Assert.Contains("work", Words(w)));
            model.HideNames = true;
            foreach (var window in all) await Settle(window);
            Assert.All(all, w => Assert.DoesNotContain("work", Words(w)));
            Assert.All(all, w => Assert.Contains("Claude ", Words(w)));
        });
    });
}
