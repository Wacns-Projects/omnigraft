using System.IO.Compression;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>Puts a file or folder into the Recycle Bin, or fails and leaves it. Windows by itself deletes for good what the bin can't take, such as when it is
/// turned off for the drive.</summary>
internal static partial class RecycleBin
{
    /// The bin takes no folder with longer paths in it.
    internal const int Longest = 240;

    public static void Put(string path)
    {
        path = Path.GetFullPath(path);
        if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories).Any(f => f.Length > Longest))
        {
            var packed = path + ".zip";
            try
            {
                File.Delete(packed);
                ZipFile.CreateFromDirectory(path, packed);
                PutWhole(packed);
            }
            catch { File.Delete(packed); throw; }
            Files.DeleteTree(path);
        }
        else PutWhole(path);
    }

    /// Never packs it, and never deletes anything itself.
    internal static void PutWhole(string path)
    {
        if (Problem(path, onlyAsks: false) is { } problem) throw new IOException($"{Phrase.Of("The Recycle Bin can't take it.")} {problem.Message}", problem);
    }

    /// Why Windows wouldn't put it there, or null. It is asked just as for the real thing, and stopped before anything is moved.
    internal static string? WhyNot(string path) => Problem(path, onlyAsks: true) is { } problem ? $"{Phrase.Of("The Recycle Bin can’t take it.")} {problem.Message}" : null;

    private static Exception? Problem(string path, bool onlyAsks)
    {
        Exception? problem = null;
        // The parts of Windows this needs only work on such a thread.
        var thread = new Thread(() => { try { Move(path, onlyAsks); } catch (Exception e) { problem = e; } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return problem;
    }

    private static void Move(string path, bool onlyAsks)
    {
        var known = typeof(IShellItem).GUID;
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, ref known, out var item));
        var work = (IFileOperation)new FileOperation();
        var watch = new Refuser { OnlyAsks = onlyAsks };
        try
        {
            // No windows, stop at the first problem, and use the bin.
            work.SetOperationFlags(0x0004 | 0x0010 | 0x0200 | 0x0400 | 0x00080000 | 0x00100000);
            work.DeleteItem(item, watch);
            var result = work.PerformOperations();
            work.GetAnyOperationsAborted(out var stopped);
            if (watch.Refused) throw new IOException(Phrase.Of("It may be turned off for this drive, or be too small."));
            if (onlyAsks) { if (watch.WasAsked) return; Marshal.ThrowExceptionForHR(result); throw new IOException(Phrase.Of("Windows doesn’t say why.")); }
            Marshal.ThrowExceptionForHR(result);
            if (stopped || Path.Exists(path)) throw new IOException(Phrase.Of("Windows stopped it."));
        }
        finally { Marshal.FinalReleaseComObject(work); Marshal.FinalReleaseComObject(item); }
    }

    /// <summary>Windows says before each deletion whether the bin takes it, and stops when told so.</summary>
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Refuser : IFileOperationProgressSink
    {
        private const uint ToTheBin = 0x80;
        private const int Stop = unchecked((int)0x80004004);
        public bool OnlyAsks { get; init; }
        public bool WasAsked { get; private set; }
        public bool Refused { get; private set; }
        public int PreDeleteItem(uint flags, nint item)
        {
            WasAsked = true;
            if ((flags & ToTheBin) != 0) return OnlyAsks ? Stop : 0;
            Refused = true;
            return Stop;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, nint item, nint name) => 0;
        public int PostRenameItem(uint flags, nint item, nint name, int result, nint made) => 0;
        public int PreMoveItem(uint flags, nint item, nint to, nint name) => 0;
        public int PostMoveItem(uint flags, nint item, nint to, nint name, int result, nint made) => 0;
        public int PreCopyItem(uint flags, nint item, nint to, nint name) => 0;
        public int PostCopyItem(uint flags, nint item, nint to, nint name, int result, nint made) => 0;
        public int PostDeleteItem(uint flags, nint item, int result, nint made) => 0;
        public int PreNewItem(uint flags, nint to, nint name) => 0;
        public int PostNewItem(uint flags, nint to, nint name, nint template, uint attributes, int result, nint made) => 0;
        public int UpdateProgress(uint total, uint done) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, ref Guid known, out IShellItem item);

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")] private class FileOperation;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IShellItem;

    // The order is that of Windows, and every method up to the last one used has to be there.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(nint sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(nint text);
        void SetProgressDialog(nint dialog);
        void SetProperties(nint properties);
        void SetOwnerWindow(nint window);
        void ApplyPropertiesToItem(nint item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(nint item, nint name, nint sink);
        void RenameItems(nint items, nint name);
        void MoveItem(nint item, nint to, nint name, nint sink);
        void MoveItems(nint items, nint to);
        void CopyItem(nint item, nint to, nint name, nint sink);
        void CopyItems(nint items, nint to);
        void DeleteItem(IShellItem item, IFileOperationProgressSink sink);
        void DeleteItems(nint items);
        void NewItem(nint to, uint attributes, nint name, nint template, nint sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool stopped);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, nint item, nint name);
        [PreserveSig] int PostRenameItem(uint flags, nint item, nint name, int result, nint made);
        [PreserveSig] int PreMoveItem(uint flags, nint item, nint to, nint name);
        [PreserveSig] int PostMoveItem(uint flags, nint item, nint to, nint name, int result, nint made);
        [PreserveSig] int PreCopyItem(uint flags, nint item, nint to, nint name);
        [PreserveSig] int PostCopyItem(uint flags, nint item, nint to, nint name, int result, nint made);
        [PreserveSig] int PreDeleteItem(uint flags, nint item);
        [PreserveSig] int PostDeleteItem(uint flags, nint item, int result, nint made);
        [PreserveSig] int PreNewItem(uint flags, nint to, nint name);
        [PreserveSig] int PostNewItem(uint flags, nint to, nint name, nint template, uint attributes, int result, nint made);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
