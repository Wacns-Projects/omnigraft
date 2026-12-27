using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

/// A page in a window of its own hides names with all the others.
public sealed partial class HiddenNamesTests
{
    [Fact]
    public void A_page_in_its_own_window_hides_names_at_once() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame(Planted(Name), before: m => { HiddenNames.Follow(m); HiddenNames.Learn(m, [Home(Name)]); });
        var own = window.OpenOut(Place.Usage)!;
        await Until(own, () => Words(own.Page).Any(w => Leaks([w]).Count > 0), "The names");
        // A dialog over that window is closed too, as over the main one.
        var dialog = new Window { Owner = own, Left = -20_000, ShowActivated = false, Content = new TextBox { Text = Name } };
        dialog.Show();
        model.HideNames = true;
        await Settle(own);
        await Until(own, () => Leaks([.. Words(own.Page)]).Count == 0, "The end of the names");
        Assert.True(!dialog.IsVisible || dialog.Content is not TextBox, "The dialog still shows the name");
        dialog.Close();
        window.Close();
    });
}
