namespace OmniGraft.Core;

/// <summary>Whether a terminal can start in a folder. It never starts in another one instead.</summary>
public static class StartFolder
{
    /// Another PC isn't even asked, because Windows would sign in there.
    internal static bool IsElsewhere(string folder)
    {
        if (!HasDrive(folder)) return true;
        try { return new DriveInfo(folder[..1]).DriveType == DriveType.Network; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return true; }
    }

    /// So that nothing on another PC is looked at.
    public static bool IsOnDrive(string folder) => !IsElsewhere(folder);

    private static bool HasDrive(string folder) => folder.Length >= 3 && char.IsAsciiLetter(folder[0]) && folder[1] == ':' && folder[2] is '\\' or '/';

    /// Why not, in words, or null. What didn’t happen for it is for the caller to say.
    public static string? Problem(string folder)
    {
        var slashes = folder.Replace('/', '\\');
        if (slashes.StartsWith(@"\\wsl$\", StringComparison.OrdinalIgnoreCase) || slashes.StartsWith(@"\\wsl.localhost\", StringComparison.OrdinalIgnoreCase))
            return Phrase.Of($"{folder} is inside Linux. A terminal here can only start in a folder on a drive of this PC.");
        if (slashes.StartsWith(@"\\", StringComparison.Ordinal) || HasDrive(folder) && IsElsewhere(folder))
            return Phrase.Of($"{folder} is on the network. A terminal here can only start in a folder on a drive of this PC.");
        if (!HasDrive(folder) || folder.Any(char.IsControl)) return Phrase.Of("Write the whole path of the folder, such as C:\\Projects.");
        if (!Directory.Exists(folder[..3])) return Phrase.Of($"Drive {char.ToUpperInvariant(folder[0])}: isn’t there now.");
        if (File.Exists(folder)) return Phrase.Of($"{folder} is a file and not a folder.");
        return Directory.Exists(folder) ? null : Phrase.Of($"{folder} isn’t there any more.");
    }
}
