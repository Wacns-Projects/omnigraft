using System.Diagnostics;
using System.Text.RegularExpressions;

using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A piece of text in a change, as the changelog marks it.</summary>
internal sealed record NewsText(string Text, bool Bold = false, bool Code = false);

/// <summary>One paragraph of a version: a change, or a line about the whole version.</summary>
internal sealed record NewsLine(bool Bullet, IReadOnlyList<NewsText> Texts);

/// <summary>What changed in one version.</summary>
internal sealed record NewsVersion(string Version, IReadOnlyList<NewsLine> Lines);

/// <summary>The repository's CHANGELOG.md, which is part of the app, so that both always say the same.</summary>
internal static partial class News
{
    public const string Releases = Updates.Project + "/releases";

    public static IReadOnlyList<NewsVersion> All()
    {
        var english = Parse(Read("CHANGELOG.md")!);
        return Phrase.Book is { } book && Read($"News/{book.Code}.md") is { } said ? In(Parse(said), english) : english;
    }

    private static string? Read(string name)
    {
        if (typeof(News).Assembly.GetManifestResourceStream(name) is not { } stream) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// A version that isn't translated is shown in English, and so is one with a line more or less than the English one, as something is missing there or no longer true.
    internal static IReadOnlyList<NewsVersion> In(IReadOnlyList<NewsVersion> said, IReadOnlyList<NewsVersion> english) =>
        [.. english.Select(e => said.FirstOrDefault(s => s.Version == e.Version && s.Lines.Select(l => l.Bullet).SequenceEqual(e.Lines.Select(l => l.Bullet))) ?? e)];

    /// Newest first, as written. What stands above the first version is about the file itself.
    internal static IReadOnlyList<NewsVersion> Parse(string markdown)
    {
        var versions = new List<NewsVersion>();
        var lines = new List<NewsLine>();
        var (text, bullet) = ("", false);
        void End()
        {
            if (text.Length > 0) lines.Add(new(bullet, Texts(text)));
            (text, bullet) = ("", false);
        }
        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()))
        {
            if (line.StartsWith("## "))
            {
                End();
                versions.Add(new(line[3..].Trim(), lines = []));
            }
            else if (line.StartsWith("- "))
            {
                End();
                (text, bullet) = (line[2..], true);
            }
            else if (line.Length == 0) End();
            else text = text.Length == 0 ? line : text + " " + line;
        }
        End();
        return versions;
    }

    private static List<NewsText> Texts(string line)
    {
        // Its links lead to other files in the repository, so only their words are kept.
        line = Link().Replace(line, "$1");
        return Marks().Split(line).Where(t => t.Length > 0).Select(t =>
            t.Length > 4 && t.StartsWith("**") && t.EndsWith("**") ? new NewsText(t[2..^2], Bold: true)
            : t.Length > 2 && t[0] == '`' && t[^1] == '`' ? new NewsText(t[1..^1], Code: true)
            : new NewsText(t)).ToList();
    }

    /// Opens a page in the browser. Only for addresses written in the code.
    public static void OpenPage(string page) => Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")] private static partial Regex Link();
    [GeneratedRegex(@"(\*\*[^*]+\*\*|`[^`]+`)")] private static partial Regex Marks();
}
