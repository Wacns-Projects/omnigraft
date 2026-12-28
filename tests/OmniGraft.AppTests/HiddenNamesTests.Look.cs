using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

public sealed partial class HiddenNamesTests
{
    [Fact]
    public void The_closer_look_at_a_limit_hides_its_names_while_it_is_open() => OnWindowThread(async () =>
    {
        var backend = Planted();
        // With its length, or nobody knows when it began.
        foreach (var account in new[] { "default", Name }) backend.Limits[account] = [new("5-hour", 42, AppTests.Now.AddHours(3), TimeSpan.FromHours(5))];
        var (model, window) = await OpenFrame(backend, before: HiddenNames.Follow);
        var page = (TokensPage)window.Go(Place.Usage);
        page.Tabs.SelectedItem = page.LimitsTab;
        var usage = (TokensModel)page.DataContext;
        await usage.CountAsync();
        await Until(window, () => usage.HasLooks && usage.CanCount);
        foreach (var key in usage.LookChoices.Skip(1).Select(c => c.Key).ToList())
        {
            usage.LookAt = key;
            await usage.Looking;
            await Settle(window);
            Assert.True(usage.HasLook);
        }
        usage.LookAt = usage.LookChoices.First(c => c.Value.Contains(Name)).Key;
        await usage.Looking;
        await Settle(window);
        Assert.NotEmpty(Leaks(Words(page.LookBox)));
        Assert.NotEmpty(Leaks(usage.Look!.Projects.Concat(usage.Look.Chats).Select(p => p.Spoken)));

        var seen = new List<double>();
        usage.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TokensModel.Look)) seen.Add(page.Opacity); };
        model.HideNames = true;
        // The page is out of sight until nothing on it has a name any more.
        await Until(window, () => page.Opacity == 1 && seen.Count > 0);
        Assert.All(seen, opacity => Assert.Equal(0, opacity));
        Assert.True(usage.HasLook);
        AssertHidden(page.LookBox, "the closer look");
        Assert.Empty(Leaks([usage.Look!.Name, usage.Look.UsedNote, .. usage.LookChoices.Select(c => c.Value)]));
        model.HideNames = false;
        await Until(window, () => Leaks(usage.Look!.Projects.Select(p => p.Spoken)).Any());
        window.Close();
    });
}
