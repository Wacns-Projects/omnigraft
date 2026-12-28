using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace OmniGraft.App;

/// <summary>What a new start can't know about a window that was left behind others, so that it is there again after an update as it was. Its place, size and page are in the settings already.
/// Never the text of a conversation, only what was looked for and chosen.</summary>
internal sealed record LeftWindow
{
    /// The windows of other programs above it, the lowest first.
    public IReadOnlyList<OtherAbove> Above { get; init; } = [];
    /// The virtual desktop it is on, when that isn't the one on screen.
    public Guid Desktop { get; init; }
    /// By the name of the place in the menu. Only those that were opened.
    public IReadOnlyDictionary<string, LeftPage> Pages { get; init; } = new Dictionary<string, LeftPage>();
}

/// <summary>Windows gives the number of a window that was closed to another one, so the program counts too.</summary>
internal sealed record OtherAbove(long Window, int Process);

/// <summary>One page of it. Each page uses the parts that it has.</summary>
internal sealed record LeftPage
{
    public double Scrolled { get; init; }
    public string Search { get; init; } = "";
    /// The key of what was chosen in the list.
    public string Chosen { get; init; } = "";
    /// The tab, the category or the view.
    public string Part { get; init; } = "";
    public string Account { get; init; } = "";
    public bool ShowsFilters { get; init; }
    /// What was opened by hand and closes with the program.
    public IReadOnlyList<string> Opened { get; init; } = [];
    /// The first row on screen, for a list that can get new ones above it, and how far down it began.
    public string First { get; init; } = "";
    public double FirstTop { get; init; }
    public LeftUsage? Usage { get; init; }
    public LeftResets? Resets { get; init; }
}

/// <summary>What was chosen in the calendar of resets.</summary>
internal sealed record LeftResets
{
    public int Period { get; init; }
    public bool IsList { get; init; }
    public string Chosen { get; init; } = "";
}

/// <summary>What was chosen under Usage and cost.</summary>
internal sealed record LeftUsage
{
    public Period Period { get; init; }
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public SplitBy Split { get; init; }
    public bool ByPrice { get; init; }
    public bool AllLines { get; init; }
    public IReadOnlyList<string> Models { get; init; } = [];
    public IReadOnlyList<string> Projects { get; init; } = [];
    public string Chat { get; init; } = "";
}

/// <summary>The file that hands it to the new version: in the folder for temporary files of this PC, and only the person's own account of Windows can read it, as a search can be a name.
/// It is there for the seconds that an update takes.</summary>
internal sealed class LeftNote(string file)
{
    /// Far more than anything that is left fits in it. Whatever is larger isn't ours.
    internal const int Most = 200_000;

    /// Each folder of accounts has a copy of OmniGraft of its own running.
    public static LeftNote Of(string root) => new(Path.Combine(Path.GetTempPath(), Program.InstanceName(root)[@"Local\".Length..] + ".left"));

    public bool Save(LeftWindow left)
    {
        try
        {
            var text = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(left), null, DataProtectionScope.CurrentUser);
            if (text.Length > Most) return false;
            File.WriteAllBytes(file, text);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { Drop(); return false; }
    }

    /// Once: it is gone before anybody looks at what it says, so that one that does harm does it only once. Null when there is none, or it can't be used.
    public LeftWindow? Take()
    {
        try
        {
            if (new FileInfo(file) is not { Exists: true } its) return null;
            var text = its.Length <= Most ? File.ReadAllBytes(file) : null;
            File.Delete(file);
            return text is null ? null : JsonSerializer.Deserialize<LeftWindow>(ProtectedData.Unprotect(text, null, DataProtectionScope.CurrentUser)) is { } left && IsWhole(left) ? left : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }

    public void Drop()
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// The file can say null where nothing here ever does.
    private static bool IsWhole(LeftWindow left) => left is { Above: not null, Pages: not null } && left.Above.All(a => a is not null)
        && left.Pages.Values.All(p => p is { Search: not null, Chosen: not null, Part: not null, Account: not null, Opened: not null, First: not null }
            && (p.Usage is null || p.Usage is { Models: not null, Projects: not null, Chat: not null }) && (p.Resets is null || p.Resets.Chosen is not null));
}
