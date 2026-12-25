using System.Buffers.Binary;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>What Windows writes down when somebody turns a program off in its Startup apps, in Settings or the Task Manager. OmniGraft only reads it.</summary>
public static class StartupApproval
{
    /// Below the current user, with a value of the same name as in the Run key.
    public const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// Microsoft doesn't describe these 12 bytes. Seen is 2 for on, and 3 with the time for off. Whatever else is there counts as not known, and nothing is said then.
    public static bool IsBlocked(object? value) => value is byte[] { Length: 12 } bytes && BinaryPrimitives.ReadInt32LittleEndian(bytes) == 3;

    /// OmniGraft is set to start with Windows, and Windows doesn't let it.
    public static bool BlocksNow()
    {
        using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        using var its = Registry.CurrentUser.OpenSubKey(Key);
        return run?.GetValue("OmniGraft") is not null && IsBlocked(its?.GetValue("OmniGraft"));
    }
}
