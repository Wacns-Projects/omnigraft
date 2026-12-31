using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>The PATH that Windows keeps for the person. Behind this, so that nothing but the real program ever reaches the real one.</summary>
public interface IUserPath
{
    /// As it is saved, with its variables by name, and whether Windows puts in their values. Null when there is none.
    (string Text, bool Expands)? Read();
    /// Null takes it away.
    void Write((string Text, bool Expands)? value);
    /// All that a terminal opened now would search, the PC's own folders first.
    string Searched { get; }
}

public sealed class WindowsPath : IUserPath
{
    private const string Place = "Environment", Name = "Path";

    private WindowsPath() { }

    /// Null for a copy with a folder of its own, such as for a trial. It must not change how the person's terminals work.
    public static IUserPath? OfThisPerson() => For(Environment.GetEnvironmentVariable("OMNIGRAFT_HOME"));
    internal static IUserPath? For(string? ownFolder) => ownFolder is null or "" ? new WindowsPath() : null;

    public string Searched => Commands.SavedPath();

    public (string Text, bool Expands)? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Place);
        if (key?.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not { } value) return null;
        return value is string text ? (text, key.GetValueKind(Name) == RegistryValueKind.ExpandString)
            : throw new GraftException(Phrase.Of("Your PATH in Windows isn’t saved as text, so it was left as it is."));
    }

    public void Write((string Text, bool Expands)? value)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Place))
            if (value is { } its) key.SetValue(Name, its.Text, its.Expands ? RegistryValueKind.ExpandString : RegistryValueKind.String);
            else key.DeleteValue(Name, throwOnMissingValue: false);
        TellPrograms();
    }

    /// Or programs that are open, such as Explorer, would start terminals with the old ones.
    internal static void TellPrograms()
    {
        const uint settingChange = 0x1A, abortIfHung = 2;
        SendMessageTimeout(0xFFFF, settingChange, 0, Place, abortIfHung, 1000, out _);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nint first, string second, uint flags, uint wait, out nint result);
}

/// <summary>Puts a folder into the text of a PATH and takes it out again. All else stays as it is, letter for letter.</summary>
internal static class PathText
{
    /// At the end, so that it never comes before another program. Also hands back just what was put in.
    public static (string Text, string Added) Add(string? text, string folder)
    {
        var added = string.IsNullOrEmpty(text) || text.EndsWith(';') ? folder : ";" + folder;
        return (text + added, added);
    }

    /// Null when it isn't there any more. Finds it also after the person moved it or put more behind it.
    public static string? Remove(string text, string added)
    {
        var folder = added.TrimStart(';');
        for (var at = text.Length; at > 0 && (at = text.LastIndexOf(folder, at - 1, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            var end = at + folder.Length;
            if (at > 0 && text[at - 1] != ';' || end < text.Length && text[end] != ';') continue;
            // The sign that came with it goes with it.
            return at > 0 && added[0] == ';' ? text[..(at - 1)] + text[end..] : text[..at] + text[Math.Min(end + 1, text.Length)..];
        }
        return null;
    }

    public static IEnumerable<string> Folders(string text) =>
        text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(f => Environment.ExpandEnvironmentVariables(f.Trim('"', ' '))).Where(Path.IsPathFullyQualified);

    public static bool Has(string text, string folder) => Folders(text).Any(f => Files.Same(f, folder));
}
