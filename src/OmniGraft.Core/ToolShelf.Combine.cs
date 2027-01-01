using System.Text;

namespace OmniGraft.Core;

/// Several commands of an app as one new one. The old ones stay as they are.
public sealed partial class ToolShelf
{
    public const int MostParts = 20;
    private const int LongestPart = 1 << 20;

    /// Their texts one after another, each under its name. What stands at the top of each, such as the tools it may use without asking, isn't carried over: together they would be allowed more than any of them.
    public static string Combined(IReadOnlyList<Tool> parts)
    {
        // Read by an agent, and so in English.
        var all = new StringBuilder("Do all of these parts, one after another and in this order.").Append('\n');
        foreach (var (part, i) in parts.Select((p, i) => (p, i))) all.Append($"\n## {i + 1}. {part.Name}\n\n{Halves(part).Body}\n");
        return all.ToString();
    }

    /// The names of what they have at the top besides a description.
    public static IReadOnlyList<string> LeftOut(IReadOnlyList<Tool> parts) => [.. parts.SelectMany(p => Halves(p).Top).Where(l => l.Length > 0 && !char.IsWhiteSpace(l[0]) && l[0] is not ('#' or '-') && l.Contains(':')).Select(l => l.Split(':')[0].Trim()).Where(n => n is not ("name" or "description")).Distinct()];

    public Tool Combine(Account to, IReadOnlyList<Tool> parts, string name, string what)
    {
        if (parts.Count is < 2 or > MostParts || parts.Any(p => p.Kind != ToolKind.Command)) throw new GraftException(Phrase.Count(MostParts, $"Choose at least two commands, and at most 1.", $"Choose at least two commands, and at most {MessageNumbers.Count(MostParts):count}."));
        return Make(to, ToolKind.Command, name, what, Combined(parts));
    }

    private static (IReadOnlyList<string> Top, string Body) Halves(Tool part)
    {
        if (!File.Exists(part.Path)) throw new GraftException(Phrase.Of($"“{part.Name}” isn’t there any more."));
        if (new FileInfo(part.Path).Length > LongestPart) throw new GraftException(Phrase.Of($"“{part.Name}” is too long for this."));
        var lines = (Files.ReadIfThere(part.Path) ?? "").TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        var end = lines[0].Trim() == "---" ? Array.FindIndex(lines, 1, l => l.Trim() == "---") : -1;
        return (end < 0 ? [] : lines[1..end], string.Join('\n', lines[(end + 1)..]).Trim());
    }
}
