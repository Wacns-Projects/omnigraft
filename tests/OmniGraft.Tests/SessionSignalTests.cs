using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SessionSignalTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly SessionSignal signal = new();

    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void Every_change_is_told_once()
    {
        var account = new Account { Provider = Provider.Claude, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") };
        var file = Path.Combine(account.HomeDir, "sessions", "1.json");
        bool Changed() => signal.HasChanged([account, Account.Default(Provider.ChatGpt)]);
        Assert.False(Changed());
        Files.WriteAtomic(file, "{}");
        Assert.True(Changed());
        Assert.False(Changed());
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
        Assert.True(Changed());
        Files.WriteAtomic(Path.Combine(account.HomeDir, "sessions", "2.txt"), "");
        Assert.False(Changed());
        File.Delete(file);
        Assert.True(Changed());
        Assert.False(Changed());
        Directory.Delete(account.HomeDir, true);
        Assert.False(Changed());
    }
}
