using System.Windows;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// In the same class as the other windows, as they all set the text size.
public sealed partial class TokensWindowTests
{
    [Fact]
    public void Planned_tasks_are_listed_with_what_came_of_them() => OnWindowThread(async () =>
    {
        var model = await ModelOf(new FakeBackend());
        var its = new PlannedWork(Guid.NewGuid(), "Summary", MainModel.LinkTo(model.Rows.First()), @"C:\made-up", "Say hello", AppTests.Now.ToLocalTime().DateTime.AddDays(1), Repeats.Daily);
        Assert.Null(await model.Planned.SaveAsync(its));
        var dialog = Off(new PlannedDialog(null, model));
        await Soon(dialog, () => dialog.List.Items.Count == 1 && dialog.EmptyText.Visibility == Visibility.Collapsed);
        await Settle(dialog);
        Assert.Equal(4, Inside<Button>(dialog.List).Count());
        Assert.Contains(Inside<TextBlock>(dialog.List), t => t.Text == "Summary");
        dialog.Close();
    });

    [Theory]
    [InlineData("Unattended")] [InlineData("Control")] [InlineData("Memory")] [InlineData("Phone")]
    public void A_risk_is_accepted_only_with_the_tick(string risk) => OnWindowThread(async () =>
    {
        var dialog = Off(RiskDialog.Example(null, Enum.Parse<Risk>(risk)));
        await Settle(dialog);
        Assert.Equal(3, dialog.List.Items.Count);
        Assert.False(dialog.Accept.IsEnabled);
        dialog.Understood.IsChecked = true;
        Assert.True(dialog.Accept.IsEnabled);
        dialog.Close();
    });
}
