using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Takes the folder of the Windows user, which has their name, out of a text that is given to others.</summary>
public static class ProfilePaths
{
    public const string Instead = "%USERPROFILE%";

    /// In every way that Windows and .NET write it: with short names, slashes, doubled backslashes, as an address of a file, and with \\?\ before it.
    public static string Hide(string text, string profile) => Hide(text, profile, Short);

    internal static string Hide(string text, string profile, Func<string, string> shorten)
    {
        if (profile.Length == 0) return text;
        // Windows may name the folder it really is, when the profile is behind a link.
        foreach (var folder in new[] { Files.Full(profile), Files.Real(profile) }.Distinct(StringComparer.OrdinalIgnoreCase))
            if (Pattern(folder, shorten) is { } pattern) text = Regex.Replace(text, pattern, Instead, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text;
    }

    private static string? Pattern(string folder, Func<string, string> shorten)
    {
        const string slash = @"[\\/]+";
        var at = Path.GetPathRoot(folder) ?? "";
        var parts = folder[at.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        // A whole drive says nothing about anyone.
        if (parts.Length == 0) return null;
        var root = at.StartsWith(@"\\") ? $@"(?:[\\/]{{2,}}[?.]{slash}UNC{slash}|[\\/]{{2,}}){string.Join(slash, at.Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape))}"
            : $@"(?:[\\/]{{2,}}[?.]{slash}|\\\?\?\\)?(?<![\p{{L}}\p{{N}}]){Regex.Escape(at.TrimEnd('\\'))}";
        var names = new List<string>();
        foreach (var part in parts)
        {
            at = Path.Combine(at, part);
            names.Add($"(?:{string.Join('|', new[] { part, Path.GetFileName(shorten(at)), Uri.EscapeDataString(part) }.Where(n => n.Length > 0).Distinct().OrderByDescending(n => n.Length).Select(Regex.Escape))})");
        }
        // Not the folder of someone whose name only begins the same. A sentence can end after it.
        return $@"{root}{slash}{string.Join(slash, names)}(?![\p{{L}}\p{{N}}_~-]|\.[\p{{L}}\p{{N}}])";
    }

    private static string Short(string path)
    {
        var text = new char[short.MaxValue];
        return GetShortPathName(path, text, text.Length) is > 0 and var length && length < text.Length ? new(text, 0, length) : path;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode)]
    private static extern int GetShortPathName(string path, [Out] char[] text, int size);
}
