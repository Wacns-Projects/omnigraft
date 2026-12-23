using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class UsageSignedOutTests
{
    [Fact]
    public async Task ASignedOutAccountIsToldToSignInWithoutRunningAnything()
    {
        var empty = Directory.CreateTempSubdirectory("og-signed-out").FullName;
        try
        {
            var account = new Account { Provider = Provider.ChatGpt, Name = "work", DataDir = empty, HomeDir = empty };
            // Twice: signing in needn't wait for a minute that nobody used.
            for (var i = 0; i < 2; i++)
                Assert.Contains("Not signed in", (await Assert.ThrowsAsync<GraftException>(() => Usage.ReadAsync(account, new(empty), []))).Message);
            Assert.Empty(Directory.EnumerateFileSystemEntries(empty));
        }
        finally { Directory.Delete(empty, true); }
    }
}
