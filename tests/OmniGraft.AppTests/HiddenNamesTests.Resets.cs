using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// The time line of resets and its calendar file, while names are hidden.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Coming_resets_and_their_calendar_file_name_nobody() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(), before: HiddenNames.Follow);
        await model.RefreshAsync(asked: true);
        var shown = model.CalendarEntries();
        Assert.NotEmpty(Leaks(shown.Select(e => e.Title)));
        model.HideNames = true;
        var hidden = model.CalendarEntries();
        Assert.Empty(Leaks(hidden.SelectMany(e => new[] { e.Id, e.Title, e.Text })));
        // Imported again, they are the same entries under another name.
        Assert.Equal(shown.Select(e => e.Id).Order(), hidden.Select(e => e.Id).Order());
        var page = (TokensPage)window.GoTo(Place.Usage);
        page.Tabs.SelectedItem = page.LimitsTab;
        await Settle(window);
        foreach (var isList in new[] { false, true })
        {
            page.Resets!.As(isList, 2);
            await Settle(window);
            AssertHidden(page.Resets, "resets");
            Assert.Empty(Leaks(page.Resets.Lines.Items.Cast<ResetRow>().Select(r => $"{r}")));
        }
        window.Close();
    });
}
