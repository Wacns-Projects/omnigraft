using System.Security.AccessControl;
using System.Security.Principal;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class LoginGuardTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    [Fact]
    public void AFolderThatEverybodyCanReadIsLeftToThePerson()
    {
        var folder = temp.Folder("open");
        var login = Path.Combine(folder, "auth.json");
        File.WriteAllText(login, "{}");
        Assert.False(LoginGuard.OthersCanRead(folder) && !OpenAbove());
        var info = new DirectoryInfo(folder);
        var access = info.GetAccessControl();
        access.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(access);
        Assert.True(LoginGuard.OthersCanRead(folder));
        LoginGuard.Close(folder);
        Assert.False(LoginGuard.OthersCanRead(folder));
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        Assert.DoesNotContain(new FileInfo(login).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(), r => r.IdentityReference.Equals(users));
        // The person can go on as before, also with a file that is new.
        File.WriteAllText(login, "{ }");
        File.WriteAllText(Path.Combine(folder, "new.json"), "{}");
        bool OpenAbove() => LoginGuard.OthersCanRead(temp.Root);
    }
}
