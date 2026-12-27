using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>What the window lets nobody do while accounts go into the Recycle Bin.</summary>
public sealed partial class TokensWindowTests
{
    [Fact]
    public void An_erased_account_leaves_the_window_and_none_is_opened_meanwhile() => OnWindowThread(async () =>
    {
        using var goesOn = new ManualResetEventSlim();
        var opened = new List<string>();
        var backend = new FakeBackend { Backups = new SlowErase(goesOn) { Gone = 1 }, Launching = a => opened.Add(a.Name) };
        var model = new MainModel(backend) { ConfirmOpen = _ => true };
        await model.LoadAsync();
        var rows = model.AllRows.Where(r => !r.Account.IsDefault).ToList();
        var erasing = model.Backup.EraseAsync(new([.. rows.Select(r => r.Account)], 0, 0, []));
        for (var i = 0; model.AllRows.Contains(rows[0]); i++) { Assert.True(i < 200, "It stayed."); await Task.Delay(25); }
        Assert.Contains(rows[1], model.AllRows);
        await model.OpenAsync(rows[1]);
        Assert.Contains("erases its data", model.Message);
        Assert.Contains("erases its data", (await model.OpenOneAsync(rows[1]))!());
        Assert.Contains("erases its data", await model.OpenTerminalAsync(rows[1]));
        Assert.Contains("erases its data", await model.OpenBrowserAsync(rows[1]));
        Assert.Contains("erases its data", (await model.SignInAsync(rows[1], false, new Progress<SignInStep>(), default)).Text());
        Assert.Empty(opened);
        Assert.Empty(backend.OpenedTerminals);
        // The apps' own accounts stay, so they open.
        await model.OpenAsync(model.AllRows.First(r => r.Account.IsDefault));
        Assert.Single(opened);
        goesOn.Set();
        await erasing;
        await model.OpenAsync(model.AllRows.First(r => r.Account.Name == rows[1].Account.Name));
        Assert.Equal(2, opened.Count);
    });

    [Fact]
    public void A_refresh_says_that_erasing_holds_it_back() => OnWindowThread(async () =>
    {
        var model = new MainModel(new FakeBackend { Backups = new SlowErase(new(true)) });
        await model.LoadAsync();
        await model.RefreshAsync(asked: true);
        Assert.NotNull(await model.Backup.LookAtEraseAsync());
        await model.RefreshAsync(asked: true);
        Assert.Contains("erases its data", model.RefreshState);
        var row = model.Rows.First();
        await model.RefreshOneAsync(row);
        Assert.Contains("erases its data", row.Asked);
    });

    /// Nothing is changed by it, so nothing has to be finished.
    [Fact]
    public void A_look_at_what_there_is_holds_no_quit() => OnWindowThread(async () =>
    {
        using var goesOn = new ManualResetEventSlim();
        BackupModel model = new(new SlowErase(goesOn) { LooksSlowly = true }, () => DateTimeOffset.Now, () => false, () => "", () => Task.CompletedTask, () => Task.CompletedTask, default);
        var look = model.LookAtEraseAsync();
        await Task.Delay(100);
        var quits = model.QuitAsync();
        Assert.Same(quits, await Task.WhenAny(quits, Task.Delay(5000)));
        var began = Environment.TickCount64;
        model.Finish(TimeSpan.FromSeconds(10));
        Assert.True(Environment.TickCount64 - began < 5000);
        goesOn.Set();
        await look;
    });

    [Fact]
    public void An_update_asked_for_while_erasing_says_that_it_waits() => OnWindowThread(async () =>
    {
        using var goesOn = new ManualResetEventSlim();
        var backend = new FakeBackend { NewVersion = "9.0.0", Backups = new SlowErase(goesOn) };
        var model = new MainModel(backend) { DownloadsUpdates = false };
        await model.CheckForUpdateAsync();
        var erasing = model.Backup.EraseAsync(new([], 0, 0, []));
        var updating = model.UpdateAsync();
        for (var i = 0; !model.UpdateStatus.Contains("erasing"); i++) { Assert.True(i < 200, model.UpdateStatus); await Task.Delay(25); }
        goesOn.Set();
        await erasing;
        await updating;
        Assert.DoesNotContain("erasing", model.UpdateStatus);
    });
}
