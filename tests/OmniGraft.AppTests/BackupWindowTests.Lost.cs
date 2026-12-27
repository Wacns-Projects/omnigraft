using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>Ways out of what an erase or a lost list leaves in the window.</summary>
public sealed partial class TokensWindowTests
{
    [Fact]
    public void Conversations_are_read_again_after_erasing_sent_their_reader_away() => OnWindowThread(async () =>
    {
        Account work = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\own\data", HomeDir = @"C:\own\home" };
        var backend = new FakeBackend();
        backend.ChatProblems["work"] = new OperationCanceledException();
        var model = new ChatsModel(backend, () => [work], () => AppTests.Now, CancellationToken.None);
        await model.LoadAsync();
        Assert.DoesNotContain("Looking", model.Status);
        Assert.Contains("erasing", model.Problem);
        backend.ChatProblems.Clear();
        var reads = 0;
        backend.LoadingChats = _ => reads++;
        // As when the person comes back to the page.
        await model.LoadIfOldAsync();
        Assert.Equal(1, reads);
        Assert.Equal("", model.Problem);
    });

    /// Windows is told of an account in the Recycle Bin only when there is one on its way.
    [Fact]
    public void Nothing_moves_while_erasing_looks_once_more() => OnWindowThread(async () =>
    {
        using var goesOn = new ManualResetEventSlim();
        BackupModel model = new(new SlowErase(goesOn) { Gone = -1 }, () => DateTimeOffset.Now, () => false, () => "", () => Task.CompletedTask, () => Task.CompletedTask, default);
        var erasing = model.EraseAsync(new([], 0, 0, []));
        await Task.Delay(200);
        Assert.True(model is { IsErasing: true, IsMoving: false });
        goesOn.Set();
        await erasing;
        Assert.False(model.IsMoving);
    });

    [Fact]
    public void The_accounts_can_be_ticked_when_the_list_is_missing_and_none_comes_back() => OnWindowThread(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var (store, tool) = (new AccountStore(Path.Combine(folder, "own")), Directory.CreateDirectory(Path.Combine(folder, "tool")).FullName);
            store.Import(Provider.Claude, "shop", tool);
            Backups its = new(store);
            its.SaveDaily();
            File.Delete(Path.Combine(store.Root, "accounts.json"));
            Directory.Delete(Path.Combine(store.Root, "profiles"), recursive: true);
            var model = new MainModel(new FakeBackend { Backups = its });
            await model.Backup.LookAsync();
            var dialog = new RestoreDialog(model.Backup);
            await dialog.Read;
            Assert.True(dialog.WithAccounts && dialog.Accept.IsEnabled);
            Assert.Contains("new one", dialog.AccountsNote.Text);
            dialog.Close();
        }
        finally { Directory.Delete(folder, recursive: true); }
    });
}
