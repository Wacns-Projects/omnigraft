using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AppLockTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    [Fact]
    public void A_password_is_checked_and_never_written()
    {
        Directory.CreateDirectory(temp.At("own"));
        AppLock.None.WithPassword("café-1234").Save(temp.At("own"));
        var read = AppLock.Read(temp.At("own"));
        Assert.True(read.IsOn && read.Fits("cafe\u0301-1234"));
        Assert.False(read.Fits("cafe-1234") || AppLock.None.Fits(""));
        Assert.DoesNotContain("1234", File.ReadAllText(temp.At("own", AppLock.FileName)));
        read.WithPassword(null).Save(temp.At("own"));
        Assert.False(File.Exists(temp.At("own", AppLock.FileName)));
    }

    [Fact]
    public void A_damaged_file_locks_nobody_out()
    {
        temp.File("{ broken", "own", AppLock.FileName);
        Assert.False(AppLock.Read(temp.At("own")).IsOn);
        Assert.NotNull(AppLock.Problem("abc"));
        Assert.Null(AppLock.Problem("abcd"));
    }
}
