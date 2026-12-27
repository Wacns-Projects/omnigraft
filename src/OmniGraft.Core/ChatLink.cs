using System.Globalization;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Names a conversation, and maybe a step in it: omnigraft://claude/ID or omnigraft://claude/ID/RECORD-OFFSET-PART, the last two as in StepPlace. Record stands for the name of the file, which stays the same
/// when Codex goes on in another one. A link can come from
/// anywhere, so it holds nothing that could be run or opened, and only shows what is found by its ID. It names no account, title or path.</summary>
public sealed partial record ChatLink(Provider Provider, string Id, uint Record = 0, long Offset = -1, int Part = 0)
{
    public const string Scheme = "omnigraft";
    public const int Longest = 200;

    public bool HasStep => Offset >= 0;

    [GeneratedRegex(@"\Aomnigraft://(claude|chatgpt|antigravity|kimi|grok)/((?:session_)?[0-9a-f-]{36})(?:/([0-9a-f]{8})-([0-9]{1,18})-([0-9]{1,8}))?/?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Form();

    /// Null for anything that isn't exactly such a link.
    public static ChatLink? Parse(string text)
    {
        if (text.Length > Longest || Form().Match(text) is not { Success: true } found || Providers.Parse(found.Groups[1].Value) is var app && !ChatResume.IsIdOf(app, found.Groups[2].Value)) return null;
        var link = new ChatLink(app, found.Groups[2].Value.ToLowerInvariant());
        return !found.Groups[3].Success ? link : link with { Record = uint.Parse(found.Groups[3].ValueSpan, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture), Offset = Of(4), Part = (int)Of(5) };

        long Of(int group) => long.Parse(found.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    /// Null when the conversation has no plain ID, or the step is in a file that isn't part of it any more.
    public static ChatLink? To(Chat chat, StepPlace? place = null)
    {
        if (chat.Helper is not null || !ChatResume.IsIdOf(chat.Home.Provider, chat.Id)) return null;
        var link = new ChatLink(chat.Home.Provider, chat.Id.ToLowerInvariant());
        if (place is not { } at) return link;
        // The conversation's own file needs no looking up.
        return Files.Same(at.File, chat.File) || FilesOf(chat).Any(f => Files.Same(f, at.File)) ? link with { Record = RecordOf(at.File), Offset = at.Offset, Part = at.Part } : null;
    }

    /// Where the step is, always in a file of this conversation. Null when that file isn't part of it.
    public StepPlace? PlaceIn(Chat chat) => !HasStep ? null
        : (RecordOf(chat.File) == Record ? chat.File : FilesOf(chat).FirstOrDefault(f => RecordOf(f) == Record)) is { } file ? new(file, Offset, Part) : null;

    private static List<string> FilesOf(Chat chat) => ChatReader.For(chat.Home).Parts(chat).Select(p => p.File).ToList();

    /// The same after the file is moved to the archive or compressed.
    private static uint RecordOf(string file)
    {
        var name = Path.GetFileName(file).ToLowerInvariant();
        return (uint)TokenRecords.Hash(name.EndsWith(".zst") ? name[..^4] : name);
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Scheme}://{Providers.Key(Provider)}/{Id}{(HasStep ? $"/{Record:x8}-{Offset}-{Part}" : "")}");
}
