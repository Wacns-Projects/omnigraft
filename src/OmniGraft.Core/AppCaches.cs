using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What a cache holds. The person sees these names before anything is deleted.</summary>
public enum CacheKind { Pages, Scripts, Graphics }

/// <summary>The caches that Chromium makes again by itself. Claude, ChatGPT, Antigravity, Edge and Chrome are all built on it. This list is the only thing that says
/// what may be deleted: a name is on it only when Chromium's own code uses it for nothing but a cache. docs/how-it-works.md names the sources.</summary>
internal static partial class AppCaches
{
    /// In the local app data of the person.
    internal const string OfKimi = "kimi-code";
    /// Once in the data folder.
    private static readonly (string Name, CacheKind Kind)[] Shared = [("ShaderCache", CacheKind.Graphics), ("GrShaderCache", CacheKind.Graphics), ("GraphiteDawnCache", CacheKind.Graphics)];
    /// In each profile, and in each of its partitions.
    private static readonly (string Name, CacheKind Kind)[] OfProfile =
        [("Cache", CacheKind.Pages), ("Shared Dictionary", CacheKind.Pages), ("Code Cache", CacheKind.Scripts),
         ("GPUCache", CacheKind.Graphics), ("DawnWebGPUCache", CacheKind.Graphics), ("DawnGraphiteCache", CacheKind.Graphics)];

    [GeneratedRegex(@"^(Default|Profile \d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] internal static partial Regex ProfileName();

    /// Those that are there. None in a folder that isn't Chromium's, and none behind a link.
    public static IReadOnlyList<(string Path, CacheKind Kind)> In(string data)
    {
        // Kimi from npm keeps it apart from its accounts. Its maker says it can be deleted at any time.
        if (Path.GetFileName(data).Equals(OfKimi, StringComparison.OrdinalIgnoreCase))
            return [.. new[] { AccountStore.Aside(Path.Combine(data, "compile")), Path.Combine(data, "compile") }.Where(IsFolder).Select(f => (f, CacheKind.Scripts))];
        if (!IsChromium(data)) return [];
        var profiles = Inside(data).Where(f => ProfileName().IsMatch(Path.GetFileName(f))).Prepend(data).ToList();
        var places = profiles.Concat(profiles.Select(p => Path.Combine(p, "Partitions")).Where(IsFolder).SelectMany(Inside));
        return Shared.Select(c => (Path: Path.Combine(data, c.Name), c.Kind)).Concat(places.SelectMany(p => OfProfile.Select(c => (Path: Path.Combine(p, c.Name), c.Kind))))
            // What an interrupted deletion left goes first, as its name is needed again.
            .SelectMany(c => new[] { (Path: AccountStore.Aside(c.Path), c.Kind), c }).Where(c => IsFolder(c.Path)).ToList();
    }

    /// Every one of them writes this file in its data folder.
    private static bool IsChromium(string data) => IsFolder(data) && new FileInfo(Path.Combine(data, "Local State")) is { Exists: true } file && !file.Attributes.HasFlag(FileAttributes.ReparsePoint);

    /// Whether an interrupted deletion left it. No cache has such an ending itself.
    internal static bool IsLeft(string cache) => Path.GetExtension(cache).Equals(Path.GetExtension(AccountStore.Aside(cache)), StringComparison.OrdinalIgnoreCase);

    /// A real folder, and no link or mount point.
    internal static bool IsFolder(string path) => new DirectoryInfo(path) is { Exists: true } folder && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static IEnumerable<string> Inside(string folder)
    {
        try { return new DirectoryInfo(folder).GetDirectories().Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint)).Select(d => d.FullName).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
