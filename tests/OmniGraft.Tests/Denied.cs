using System.Security.AccessControl;
using System.Security.Principal;

namespace OmniGraft.Tests;

/// <summary>Takes this user the right to read a file, until it is disposed of.</summary>
internal static class Denied
{
    public static IDisposable Reading(string file)
    {
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        void Change(Action<FileSecurity> how)
        {
            var its = new FileInfo(file);
            var rights = its.GetAccessControl(AccessControlSections.Access);
            how(rights);
            its.SetAccessControl(rights);
        }
        Change(r => r.AddAccessRule(rule));
        return new Undo(() => Change(r => r.RemoveAccessRule(rule)));
    }

    private sealed class Undo(Action what) : IDisposable { public void Dispose() => what(); }
}
