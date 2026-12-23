using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace OmniGraft.Tests;

/// <summary>Puts a made-up entry into Windows Credential Manager and takes it out again.</summary>
internal static class TestCredential
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags, Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public int BlobSize;
        public nint Blob;
        public int Persist, AttributeCount;
        public nint Attributes;
        public string? TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredWriteW")]
    private static extern bool CredWrite(ref Credential credential, int flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CredDeleteW")]
    private static extern bool CredDelete(string name, int type, int flags);

    public static void Write(string name, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            // Generic, and only until this person signs out of Windows.
            var entry = new Credential { Type = 1, TargetName = name, BlobSize = bytes.Length, Blob = blob, Persist = 1, UserName = "test" };
            if (!CredWrite(ref entry, 0)) throw new Win32Exception();
        }
        finally { Marshal.FreeHGlobal(blob); }
    }

    public static void Delete(string name)
    {
        if (!CredDelete(name, 1, 0)) throw new Win32Exception();
    }
}
