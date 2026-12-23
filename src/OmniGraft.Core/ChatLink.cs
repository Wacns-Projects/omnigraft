using System.Globalization;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Names a conversation, and maybe a step in it: omnigraft://claude/ID or omnigraft://claude/ID/FROMEND-OFFSET-PART, the last two as in StepPlace. A link can come from
/// anywhere, so it holds nothing that could be run or opened, and only shows what is found by its ID. It names no account, title or path.</summary>
public sealed partial record ChatLink(Provider Provider, string Id, int FromEnd = 0, long Offset = -1, int Part = 0)
{
    public const string Scheme = "omnigraft";
    public const int Longest = 200;

    public bool HasStep => Offset >= 0;

    [GeneratedRegex(@"\Aomnigraft://(claude|chatgpt|antigravity)/([0-9a-f-]{36})(?:/([0-9]{1,4})-([0-9]{1,18})-([0-9]{1,8}))?/?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Form();

    /// Null for anything that isn't exactly such a link.
    public static ChatLink? Parse(string text)
    {
        if (text.Length > Longest || Form().Match(text) is not { Success: true } found || !ChatResume.IsId(found.Groups[2].Value)) return null;
        var link = new ChatLink(Providers.Parse(found.Groups[1].Value), found.Groups[2].Value.ToLowerInvariant());
        return !found.Groups[3].Success ? link : link with { FromEnd = (int)Of(3), Offset = Of(4), Part = (int)Of(5) };

        long Of(int group) => long.Parse(found.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    /// Null when the conversation has no plain ID, or the step is in a file that isn't part of it any more.
    public static ChatLink? To(Chat chat, StepPlace? place = null)
    {
        if (!ChatResume.IsId(chat.Id)) return null;
        var link = new ChatLink(chat.Home.Provider, chat.Id.ToLowerInvariant());
        if (place is not { } at) return link;
        // From the end, so that it stays right when an older part is missing. The conversation's own file needs no looking up.
        var fromEnd = Files.Same(at.File, chat.File) ? 0 : FilesOf(chat).FindIndex(f => Files.Same(f, at.File));
        return fromEnd < 0 ? null : link with { FromEnd = fromEnd, Offset = at.Offset, Part = at.Part };
    }

    /// Where the step is, always in a file of this conversation. Null when it hasn't as many.
    public StepPlace? PlaceIn(Chat chat) => !HasStep ? null
        : (FromEnd == 0 ? chat.File : FilesOf(chat).ElementAtOrDefault(FromEnd)) is { } file ? new(file, Offset, Part) : null;

    private static List<string> FilesOf(Chat chat) => ChatReader.For(chat.Home.Provider).Parts(chat).Select(p => p.File).Reverse().ToList();

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Scheme}://{Providers.Key(Provider)}/{Id}{(HasStep ? $"/{FromEnd}-{Offset}-{Part}" : "")}");
}
