using System.Security.AccessControl;
using System.Security.Principal;

namespace OmniGraft.Core;

/// <summary>Finds accounts whose folder other Windows users of this PC can read, and leaves it to the person's own Windows user. In the usual place Windows sees to that itself, so it is about folders on another drive.</summary>
public static class LoginGuard
{
    private static readonly SecurityIdentifier Windows = new(WellKnownSidType.LocalSystemSid, null), Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    /// Groups that anybody on this PC is in.
    private static readonly SecurityIdentifier[] Everybody =
    [
        new(WellKnownSidType.WorldSid, null), new(WellKnownSidType.BuiltinUsersSid, null), new(WellKnownSidType.AuthenticatedUserSid, null), new(WellKnownSidType.InteractiveSid, null), new(WellKnownSidType.BuiltinGuestsSid, null),
    ];

    /// Those that are signed in, or may be, in a folder that others can read. One that OmniGraft only reads is left out.
    public static IReadOnlyList<Account> Open(IEnumerable<Account> accounts) =>
        [.. accounts.Where(a => a is { LimitsOnly: false, IsPlace: false } && FoldersOf(a).Any(OthersCanRead) && SignIn.Read(a).SignedIn != false)];

    /// Takes everybody else's right to these folders away. What the person gave to a single other user stays, and so does ChatGPT's sandbox.
    public static void Close(Account account)
    {
        account.RefuseIfOnlyRead();
        foreach (var folder in FoldersOf(account).Where(OthersCanRead)) Close(folder);
        if (account.Provider == Provider.ChatGpt) CodexSandbox.LetIn(HomeOf(account));
    }

    private static string HomeOf(Account account) => account.HomeDir ?? TokenRecords.Home(account);

    private static IEnumerable<string> FoldersOf(Account account)
    {
        // The usual Antigravity keeps its sign-in in Credential Manager.
        IEnumerable<string?> all = account is { IsDefault: true, Provider: Provider.Antigravity } ? []
            : [HomeOf(account), account.DataDir ?? (account is { IsDefault: true, Provider: Provider.Claude } ? Usage.DefaultClaudeData() : null)];
        return all.OfType<string>().Where(IsGuarded).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// Only a drive of this PC that keeps rights.
    private static bool IsGuarded(string folder)
    {
        try { return Directory.Exists(folder) && TokenPlaces.HasDrive(folder) && new DriveInfo(folder[..1]) is { DriveType: DriveType.Fixed, DriveFormat: "NTFS" or "ReFS" }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static bool OthersCanRead(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Any(r => r.AccessControlType == AccessControlType.Allow && (r.FileSystemRights & FileSystemRights.ReadData) != 0 && Everybody.Contains(r.IdentityReference));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    internal static void Close(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            var access = info.GetAccessControl();
            // What comes from further up goes, and with it what everybody has there.
            access.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (var group in Everybody) access.PurgeAccessRules(group);
            using var me = WindowsIdentity.GetCurrent();
            foreach (var who in new[] { me.User!, Windows, Admins })
                access.AddAccessRule(new(who, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(access);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or PrivilegeNotHeldException)
        { throw new GraftException(Phrase.Of($"The rights of {folder} couldn’t be changed: {e.Message}")); }
        if (OthersCanRead(folder)) throw new GraftException(Phrase.Of($"Others can still read {folder}. Look at its properties in Windows, under Security."));
    }
}
