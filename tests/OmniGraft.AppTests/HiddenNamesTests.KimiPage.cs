using System.Windows;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// The question before Kimi's web page is stopped. It is here because the box that asks is shared by all tests.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void Stopping_the_web_page_asks_first_and_says_what_is_lost() => OnWindowThread(async () =>
    {
        var (backend, model) = await KimiAndGrok();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        var row = RowOf(model, Provider.Kimi, "moon");
        await model.OpenPageAsync(row);
        var (asked, answer) = (new List<string>(), MessageBoxResult.Cancel);
        QuestionBox.Show = (_, text, _, _, _) => { asked.Add(text); return answer; };
        var stop = window.Accounts.Actions.Single(a => a.Fits(row) && a.Label(row).StartsWith("Stop"));
        stop.Do(row);
        Assert.Contains("“moon”", Assert.Single(asked));
        Assert.Contains("is cut off", asked[0]);
        Assert.Contains("conversations stay", asked[0]);
        Assert.True(row.PageIsOn);
        answer = MessageBoxResult.OK;
        stop.Do(row);
        await Comes(() => !row.PageIsOn);
        Assert.Empty(backend.KimiPages);
        Assert.Equal("Kimi’s web page was stopped.", row.Opened);
        window.Close();
    });
}
