using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class ProgramsTests
{
    [Fact]
    public void An_app_is_chosen_and_the_answer_stands_on_its_line() => TokensWindowTests.OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var box = new ProgramsBox { DataContext = new MainModel(backend, () => AppTests.Now) };
        await box.LookAsync();
        Assert.Equal(@"C:\usual\Claude.exe", box.ClaudeLine.Note);
        await box.SetAsync(Provider.Antigravity, @"D:\mine\Antigravity.exe");
        Assert.Equal((@"You chose this one: D:\mine\Antigravity.exe", System.Windows.Visibility.Visible), (box.AntigravityLine.Note, box.AntigravityUsual.Visibility));
        await box.SetAsync(Provider.Antigravity, @"D:\wrong.exe");
        Assert.EndsWith("Not that one.", box.AntigravityLine.Note);
        await box.SetAsync(Provider.Antigravity, null);
        Assert.Equal((@"C:\usual\Antigravity.exe", System.Windows.Visibility.Collapsed), (box.AntigravityLine.Note, box.AntigravityUsual.Visibility));
    });

    [Fact]
    public void A_settings_folder_is_chosen_for_a_command() => TokensWindowTests.OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var box = new UsualFoldersBox { DataContext = new MainModel(backend, () => AppTests.Now) };
        await box.LookAsync();
        Assert.Equal(@"C:\usual\Kimi", box.KimiLine.Note);
        await box.SetAsync(Provider.Kimi, @"D:\mine");
        Assert.Equal((@"You chose this one: D:\mine", System.Windows.Visibility.Visible), (box.KimiLine.Note, box.KimiUsual.Visibility));
        await box.SetAsync(Provider.Kimi, "wrong");
        Assert.EndsWith("Nothing of it was found there.", box.KimiLine.Note);
        await box.SetAsync(Provider.Kimi, null);
        Assert.Equal(System.Windows.Visibility.Collapsed, box.KimiUsual.Visibility);
    });

    [Fact]
    public void An_account_with_a_key_says_so() => TokensWindowTests.OnWindowThread(async () =>
    {
        var backend = new FakeBackend();
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => r.Name == "work");
        (row.SignIn, row.UsesKey) = (new(false, null), true);
        Assert.Equal("Uses a key in the terminal", row.Identity);
        row.UsesKey = false;
        Assert.Equal("Not signed in", row.Identity);
    });
}
