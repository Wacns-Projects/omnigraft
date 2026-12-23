using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace OmniGraft.Core;

/// <summary>Reads one entry of Windows Credential Manager, asked for by its name. Never writes and never lists.</summary>
internal static class CredentialManager
{
    private const int Generic = 1, NotFound = 1168;

    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public int Flags, Type;
        public nint TargetName, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int BlobSize;
        public nint Blob;
        public int Persist, AttributeCount;
        public nint Attributes, TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredReadW")]
    private static extern bool CredRead(string name, int type, int flags, out nint credential);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(nint credential);

    /// Null when there is no such entry.
    public static string? Read(string name)
    {
        if (!CredRead(name, Generic, 0, out var found))
            return Marshal.GetLastPInvokeError() is var error && error == NotFound ? null : throw new Win32Exception(error);
        try
        {
            var entry = Marshal.PtrToStructure<Credential>(found);
            return entry.Blob == 0 ? "" : Marshal.PtrToStringUTF8(entry.Blob, entry.BlobSize);
        }
        finally { CredFree(found); }
    }
}
