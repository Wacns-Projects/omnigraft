using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>The roadmap says what is out and what isn't. A version that is out has nothing open, and one to come has nothing ticked.</summary>
public class RoadmapTests
{
    private sealed record Part(string Name, Version? Version, int Open, int Done);

    private static string Text(string file, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", file)).ReplaceLineEndings("\n");

    private static Version Full(string version) => Version.Parse(version.Count(c => c == '.') == 1 ? version + ".0" : version);

    private static Version Current => Full(Regex.Match(Text("Directory.Build.props"), "<Version>([0-9.]+)</Version>").Groups[1].Value);

    private static List<Part> Parts() =>
        [.. Regex.Split(Text("ROADMAP.md"), "^## ", RegexOptions.Multiline).Skip(1).Select(part =>
        {
            var name = part.Split('\n')[0];
            var number = Regex.Match(name, @"^([0-9.]+):");
            return new Part(name, number.Success ? Full(number.Groups[1].Value) : null,
                Regex.Count(part, @"^- \[ \]", RegexOptions.Multiline), Regex.Count(part, @"^- \[x\]", RegexOptions.Multiline));
        })];

    [Fact]
    public void A_version_that_is_out_has_nothing_open_and_a_later_one_nothing_ticked()
    {
        var parts = Parts().Where(p => p.Version is not null).ToList();
        Assert.True(parts.Count > 50);
        Assert.Empty(parts.Where(p => p.Version <= Current && p.Open > 0).Select(p => $"open, but out: {p.Name}"));
        Assert.Empty(parts.Where(p => p.Version > Current && p.Done > 0).Select(p => $"ticked, but not out: {p.Name}"));
    }

    /// Each version to come is one release. Many small ones cost everybody time.
    [Fact]
    public void Versions_to_come_are_whole_ones_in_order()
    {
        var names = Parts().Where(p => p.Version is not null).Select(p => p.Name.Split(':')[0]).ToList();
        Assert.DoesNotContain(names, n => Full(n) > Current && n.Count(c => c == '.') != 1);
        Assert.Equal(names.Count, names.Distinct().Count());
        var toCome = names.Select(Full).Where(v => v > Current).ToList();
        Assert.Equal(toCome.Order(), toCome);
    }

    [Fact]
    public void The_table_names_every_version_once_with_its_open_items()
    {
        var rows = Regex.Matches(Text("ROADMAP.md"), @"^\| ([0-9.]+|–) \| (.+?) \| ([0-9]+|Done) \|$", RegexOptions.Multiline)
            .Select(m => (Name: m.Groups[1].Value == "–" ? m.Groups[2].Value : $"{m.Groups[1].Value}: {m.Groups[2].Value}", State: m.Groups[3].Value));
        var parts = Parts().Where(p => p.Version is not null || p.Name == "Parked").Select(p => (p.Name, State: p.Open == 0 ? "Done" : $"{p.Open}"));
        Assert.Equal(parts.Order(), rows.Order());
    }

    [Fact]
    public void Every_plan_in_the_comparison_is_a_part_of_the_roadmap()
    {
        var known = Parts().Select(p => p.Version is null ? p.Name : p.Name.Split(':')[0]).ToHashSet();
        var plans = Text(Path.Combine("docs", "features.md")).Split('\n').Select(line => line.Split('|'))
            .Where(cells => cells.Length == 8 && cells[4].Trim() is not ("Plan" or "---"))
            .SelectMany(cells => cells[4].Split(',').Select(plan => (Feature: cells[1].Trim(), Plan: plan.Trim()))).ToList();
        Assert.True(plans.Count > 500);
        Assert.Empty(plans.Where(p => !known.Contains(p.Plan)).Select(p => $"{p.Feature}: {p.Plan}").Distinct());
    }
}
