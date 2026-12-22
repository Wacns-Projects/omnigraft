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
            var error = await Assert.ThrowsAsync<GraftException>(() => Usage.ReadAsync(account));
            Assert.Contains("Not signed in", error.Message);
            Assert.Empty(Directory.EnumerateFileSystemEntries(empty));
        }
        finally { Directory.Delete(empty, true); }
    }
}
