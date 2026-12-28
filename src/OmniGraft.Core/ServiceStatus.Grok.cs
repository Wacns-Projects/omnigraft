using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OmniGraft.Core;

/// xAI offers its status page to programs only as a feed: every fault of the past months, once for each part that it is in, with all that was said about it.
public static partial class ServiceStatus
{
    /// What an account of the command doesn't use. A part that isn't known here is kept, as with the other makers.
    private static readonly string[] NotOfGrokBuild =
    [
        "Grok API", "Grok Bot", "Grok: Android", "Grok: iOS", "Grok: Imagine", "Grok: Voice", "Origin",
        "Grok Build: Agent SDK", "Grok Build: Automations", "Grok Build: Cloud Agents", "Grok Build: cursor.com", "Grok Build: Dashboard", "Grok Build: Desktop", "Grok Build: iOS", "Grok Build: Review Agents",
    ];

    [GeneratedRegex(@"^\s*\[(?<part>[^\]]+)\]\s*(?<title>.*)$", RegexOptions.Singleline)] private static partial Regex PartAndTitle();
    /// The first is the state as a whole. The words of each message follow, with the newest one first.
    [GeneratedRegex("<h3>(?<word>[^<]*)</h3>", RegexOptions.IgnoreCase)] private static partial Regex States();
    private const string Whole = "status:";
    private static readonly string[] Over = ["resolved", "completed", "complete", "closed", "fixed", "over", "cancelled", "canceled", "scheduled", "planned", "upcoming", "maintenance", "postmortem"];

    private sealed record Entry(string Id, string Part, ServiceFault Fault);

    /// Null when this isn't such a feed.
    private static List<ServiceFault>? ParseFeed(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            if (XDocument.Load(reader).Root is not { Name.LocalName: "rss" } root || root.Element("channel") is not { } channel) return null;
            // One without a name of its own stands alone.
            return [.. channel.Elements("item").Select(EntryOf).OfType<Entry>().Where(e => !NotOfGrokBuild.Any(n => e.Part.StartsWith(n, StringComparison.OrdinalIgnoreCase)))
                .GroupBy(e => e.Id.Length > 0 ? e.Id : Guid.NewGuid().ToString())
                .Select(parts => parts.First().Fault with { Impact = Impacts[parts.Min(e => Array.IndexOf(Impacts, e.Fault.Impact))], Since = parts.Min(e => e.Fault.Since), MayBeFixed = parts.All(e => e.Fault.MayBeFixed) })];
        }
        catch (XmlException) { return null; }
    }

    /// Null for what is over or planned. The feed was only ever seen without an open fault, so nobody knows the words of one, and a word that isn't known leaves the entry in.
    private static Entry? EntryOf(XElement item)
    {
        var (named, said) = (PartAndTitle().Match(item.Element("title")?.Value ?? ""), States().Matches(item.Element("description")?.Value ?? ""));
        var kinds = item.Elements("category").Select(c => c.Value.Trim().ToLowerInvariant()).ToList();
        var impact = kinds.Contains("outage") ? "major" : kinds.Contains("disruption") ? "minor" : NoImpact;
        var words = said.Select(m => m.Groups["word"].Value.Trim().ToLowerInvariant()).ToList();
        var states = words.Where(w => w.StartsWith(Whole, StringComparison.Ordinal)).Take(1).Select(w => w[Whole.Length..].Trim()).Concat(words.Where(w => !w.StartsWith(Whole, StringComparison.Ordinal)).Take(1))
            .Concat(kinds.Where(k => k is not ("outage" or "disruption" or "info"))).ToList();
        if (!named.Success || states.Any(s => s.Split((char[])[' ', '-', '_', '/']).Any(Over.Contains))) return null;
        return new(item.Element("guid")?.Value.Trim() ?? "", named.Groups["part"].Value, new(Short(named.Groups["title"].Value), impact, Time(item.Element("pubDate")?.Value), states.Contains(Watching)));
    }
}
