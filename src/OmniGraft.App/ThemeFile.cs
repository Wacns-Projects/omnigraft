using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Two colours in a small file, to keep or to give to others. It holds nothing else, and nothing else in it is ever used: no path, no picture and nothing that could run.</summary>
internal static class ThemeFile
{
    public const string Ending = ".omnigraft-theme";
    private static readonly string Kinds = "*" + Ending;
    public static string Filter => Phrase.Of($"OmniGraft theme ({Kinds})") + $"|{Kinds}|" + Phrase.Of("All files") + "|*.*";
    private const string Kind = "omnigraft-theme";
    private const int Longest = 64 << 10, Version = 1;

    public static void Save(string file, string page, string accent) => Files.WriteAtomic(file, Encoding.UTF8.GetBytes(
        new JsonObject { ["format"] = Kind, ["version"] = Version, ["background"] = page, ["accent"] = accent }.ToJsonString(new() { WriteIndented = true }) + "\n"));

    /// Both colours, checked. Says why when it isn't such a file.
    public static (string Page, string Accent) Read(string file)
    {
        JsonElement its;
        try { its = StrictJson.Read(file, Longest, waits: false); }
        catch (Exception e) when (StrictJson.IsDamage(e)) { throw new GraftException(Phrase.Of("It is no OmniGraft theme, or it is damaged.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The file can’t be opened. It may have been moved, or another program may be using it.")); }
        string? Text(string name) => its.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (its.ValueKind != JsonValueKind.Object || Text("format") != Kind) throw new GraftException(Phrase.Of("It is no OmniGraft theme."));
        if (!its.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number < 1) throw new GraftException(Phrase.Of("It is damaged."));
        if (number > Version) throw new GraftException(Phrase.Of("It was made by a later version of OmniGraft. Update OmniGraft first."));
        return Shade.Clean(Text("background")) is { Length: > 0 } page && Shade.Clean(Text("accent")) is { Length: > 0 } accent ? (page, accent)
            : throw new GraftException(Phrase.Of("Its colours have to be written with # and six digits or letters from A to F, such as #1E6FC4."));
    }
}
