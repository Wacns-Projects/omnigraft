namespace OmniGraft.Core;

/// <summary>Moves the files of an added account to another folder or drive, and leaves a link where they were. So whatever knows the account by its folder goes on as before.</summary>
public static class AccountPlace
{
    private const string FolderName = "OmniGraft accounts";

    public static bool CanMove(AccountStore store, Account account) => !account.Imported && store.OwnFolderOf(account) is { } folder && Directory.Exists(folder);
    /// Where they are, when that isn't the usual place.
    public static string? Of(AccountStore store, Account account) => store.OwnFolderOf(account) is { } folder && Files.IsLink(folder) ? Files.Real(folder) : null;

    /// <param name="to">A folder in which one is made for it, or null to bring them back.</param>
    public static void Move(AccountStore store, Account account, string? to, CancellationToken cancel) => Move(store, account, to, cancel, a =>
        AccountStore.IsOpen(a) || Running.Find(a) is not null ? Phrase.Of("It is open. Quit it first.") : new RunningCommands.OneLook().Why(a.HomeDir!));

    internal static void Move(AccountStore store, Account account, string? to, CancellationToken cancel, Func<Account, string?> why)
    {
        if (!CanMove(store, account)) throw new GraftException(Phrase.Of("Only the files of accounts that OmniGraft made can be moved."));
        if (why(account) is { } busy) throw new GraftException(busy);
        var link = store.OwnFolderOf(account)!;
        var moved = Of(store, account);
        if (to is null && moved is null) return;
        if (to is not null && moved is not null) throw new GraftException(Phrase.Of("Its files are in another folder already. Move them back first."));
        var from = moved ?? link;
        var target = link;
        if (to is not null)
        {
            to = Files.Full(to);
            if (!Directory.Exists(to) || !TokenPlaces.HasDrive(to) || new DriveInfo(to[..1]) is not { DriveType: DriveType.Fixed, DriveFormat: "NTFS" or "ReFS" }) throw new GraftException(Phrase.Of("Choose a folder on a drive that is built into this PC. A network, a USB stick or a cloud folder can be gone when the app needs it."));
            var real = Files.Real(to);
            if (Files.Same(real, Files.Real(store.Root)) || Files.IsInside(real, Files.Real(store.Root)) || store.All().Any(a => new[] { a.DataDir, a.HomeDir }.OfType<string>().Any(f => Directory.Exists(f) && (Files.Same(real, Files.Real(f)) || Files.IsInside(real, Files.Real(f))))))
                throw new GraftException(Phrase.Of("This folder belongs to OmniGraft or to one of your accounts. Choose another one."));
            target = Path.Combine(real, FolderName, Providers.Key(account.Provider), Path.GetFileName(link));
            if (Path.Exists(target)) throw new GraftException(Phrase.Of($"{target} is there already. Choose another folder."));
        }
        // From here on nobody opens it, in no OmniGraft on this PC, and it isn't moved twice at once.
        using var note = Begin(store.Root, account);
        if (why(account) is { } begun) throw new GraftException(begun);
        var (next, aside) = (target + ".moving", link + ".moved");
        if (Path.Exists(aside)) throw new GraftException(Phrase.Of($"{aside} is left from an earlier move. Look at it, then delete it."));
        try
        {
            for (var isAgain = false; ; isAgain = true)
            {
                using (LoginUse.Alone(account, TimeSpan.FromSeconds(5)))
                {
                    if (Directory.Exists(next)) Files.DeleteTree(next);
                    if (!Files.HasRoom(Path.GetDirectoryName(target)!, SizeOf(new(from)) + (256L << 20))) throw new GraftException(Phrase.Of("There isn’t enough room on that drive."));
                    Directory.CreateDirectory(next);
                    // On another drive anybody of this PC could read them, so that is over before the first one is there.
                    if (to is not null) LoginGuard.Close(next);
                    Copy(new(from), next, cancel);
                }
                if (why(account) is { } opened) throw new GraftException(opened);
                cancel.ThrowIfCancellationRequested();
                // Whatever was written meanwhile would be missing.
                if (IsSame(new(from), new(next))) break;
                if (isAgain) throw new GraftException(Phrase.Of("Something keeps writing into its files, so they weren’t moved. Close what uses the account, then try again."));
            }
            if (to is not null)
            {
                Files.Move(next, target);
                try
                {
                    Files.Move(link, aside);
                    try { Files.CreateJunction(link, target); }
                    catch { Files.Move(aside, link); throw; }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    try { Files.DeleteTree(target); }
                    catch (Exception x) when (x is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The files couldn’t be moved, and are where they were. A copy of them with the sign-in is still in {target}. Delete it. {e.Message}")); }
                    throw;
                }
            }
            else
            {
                // Only the link goes.
                Directory.Delete(link);
                try { Files.Move(next, link); }
                catch { Files.CreateJunction(link, from); throw; }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException or OperationCanceledException)
        {
            try { if (Directory.Exists(next)) Files.DeleteTree(next); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The files couldn’t be moved, and are where they were. A copy of them with the sign-in is still in {next}. Delete it. {e.Message}")); }
            if (e is GraftException or OperationCanceledException) throw;
            throw new GraftException(Phrase.Of($"The files couldn’t be moved, and are where they were. {e.Message}"));
        }
        // What was said about single files and folders doesn't come along with a copy.
        if (account.Provider == Provider.ChatGpt) CodexSandbox.LetIn(account.HomeDir!);
        var old = to is null ? from : aside;
        try { Files.DeleteTree(old); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The files were moved, but some of the old ones couldn’t be deleted: {old}")); }
    }

    private static string NoteOf(string root, Account account) => Path.Combine(root, $"moving-{TokenRecords.Hash(Files.Full(account.HomeDir!).ToUpperInvariant()):x16}.lock");

    /// Windows takes the file away when whoever holds it ends, however that happens.
    private static FileStream Begin(string root, Account account)
    {
        try { return new(NoteOf(root, account), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Files.IsInUse(e) || e is UnauthorizedAccessException ? IsUnderWay : Phrase.Of($"The files couldn’t be moved, and are where they were. {e.Message}")); }
    }

    private static string IsUnderWay => Phrase.Of("Its files are being moved. Wait until that is done.");
    /// Why the account can't be used now, or null.
    internal static string? WhyMoving(string root, Account account) => account.HomeDir is not null && !account.IsDefault && IsHeld(NoteOf(root, account)) ? IsUnderWay : null;

    /// One that is there and that nobody holds is left from a power cut.
    private static bool IsHeld(string file)
    {
        if (!File.Exists(file)) return false;
        try { using var its = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return false; }
        catch (FileNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    private static bool IsSame(DirectoryInfo from, DirectoryInfo to)
    {
        var (files, copies) = (from.GetFiles().Where(IsCopied).ToList(), to.GetFiles().ToDictionary(f => f.Name));
        var (folders, others) = (from.GetDirectories(), to.GetDirectories().ToDictionary(f => f.Name));
        return files.Count == copies.Count && folders.Length == others.Count
            && files.All(f => copies.TryGetValue(f.Name, out var copy) && copy.Length == f.Length && copy.LastWriteTimeUtc == f.LastWriteTimeUtc)
            && folders.All(f => others.TryGetValue(f.Name, out var copy) && (f.Attributes.HasFlag(FileAttributes.ReparsePoint) || IsSame(f, copy)));
    }

    /// Ours is held while the files are copied, and is made anew where it is needed.
    private static bool IsCopied(FileInfo file) => file.Name != LoginUse.FileName;

    private static long SizeOf(DirectoryInfo folder) => folder.EnumerateFiles().Sum(f => f.Length) + folder.EnumerateDirectories().Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint)).Sum(SizeOf);

    /// Links stay links. Each file is checked by its length, and a link that can't be made anew ends it.
    internal static void Copy(DirectoryInfo from, string to, CancellationToken cancel)
    {
        Directory.CreateDirectory(to);
        foreach (var file in from.EnumerateFiles().Where(IsCopied))
        {
            cancel.ThrowIfCancellationRequested();
            var its = file.CopyTo(Path.Combine(to, file.Name));
            if (its.Length != file.Length) throw new IOException(Phrase.Of($"{file.Name} wasn’t copied whole."));
        }
        foreach (var folder in from.EnumerateDirectories())
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) Files.CreateJunction(Path.Combine(to, folder.Name), folder.LinkTarget ?? throw new IOException(Phrase.Of($"The link {folder.Name} can’t be read.")));
            else Copy(folder, Path.Combine(to, folder.Name), cancel);
    }
}
