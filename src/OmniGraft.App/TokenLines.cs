using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum Period { Today, Week, Month, All, Own }
internal enum SplitBy { Account, Model, Project, Chat }

/// <summary>One column of the chart. Height is a part of the highest, from 0 to 1.</summary>
internal sealed record TokenBar(string Spoken, double Height)
{
    public GridLength Above => new(1 - Height, GridUnitType.Star);
    public GridLength Filled => new(Height, GridUnitType.Star);
    /// How the column is made up, from the bottom, in parts that add up to 1. Empty for one that isn't split by app.
    public IReadOnlyList<(Provider App, double Share)> Parts { get; init; } = [];
    public override string ToString() => Spoken;
}

/// <summary>An app in the legend.</summary>
internal sealed record AppKey(Provider Provider)
{
    public string Name => Providers.Label(Provider);
}

/// <summary>The limits of one account that are running now.</summary>
internal sealed record LimitGroup(string Name, Provider Provider, IReadOnlyList<TokenLine> Lines);

/// <summary>One line of the list. Share is a percentage of the largest line. Chat is the key of a chat that can be opened; it holds a folder, so it is never shown.</summary>
internal sealed record TokenLine(string Name, string Detail, string Tokens, string Price, double Share, string Chat = "")
{
    /// Whether it is compared with the largest line, by a bar.
    public bool Compares { get; init; } = true;
    /// The app the whole line belongs to, for its colour. Null for one that several apps share, and where nothing is coloured.
    public Provider? Provider { get; init; }
    /// The names of its apps, where the name of the line doesn't have them.
    public string Apps { get; init; } = "";
    /// The limit and its account apart, where the line is about one.
    public string Limit { get; init; } = "";
    public string Owner { get; init; } = "";
    public LimitRow? Read { get; init; }
    public bool IsRead => Read is not null;
    public string AsOf { get; init; } = "";
    /// What is left or used of the limit, in words.
    public string LimitText => Read is { } read ? read.LeftText + AsOf : Phrase.Of("Not known", "a limit");
    public string LimitSpoken => Phrase.Of($"{Name} limit, {LimitText}{Read?.SpokenMark}");
    public string Under => string.Join(Phrase.Comma, new[] { Apps, Detail }.Where(t => t.Length > 0));
    public bool Opens => Chat.Length > 0;
    public string OpenText => Phrase.Of($"Show the replies of {Name}, {Detail}");
    public string PriceText => Price.Length > 0 ? Price : "-";
    /// Without a number, the app saved none, and that isn't zero.
    public string TokensText => Tokens.Length > 0 ? Phrase.Of($"{Tokens} tokens") : Phrase.Of("tokens not recorded");
    public override string ToString() => Tokens.Length == 0 ? $"{Name}, {TokensText}" : $"{Name}, {TokensText}, {(Price.Length > 0 ? Price : Phrase.Of("no known price"))}";
}

/// <summary>The window of a limit that is running now: from its last reset to the next. Used is whether any of the limit is gone.</summary>
internal sealed record WindowStart(Account Account, string Label, DateTimeOffset Start, DateTimeOffset Resets, bool Used = true)
{
    /// The limit itself, as last read. Null when it isn't known.
    public LimitRow? Read { get; init; }
    /// When that was, once it matters.
    public string AsOf { get; init; } = "";
}

/// <summary>A model or project the window can be narrowed to. Name is its path when two projects have the same name. Chosen is shared by the whole list.</summary>
internal sealed class FilterChoice((string Key, string Name, string Path) what, HashSet<string> chosen, Action changed) : Observable
{
    public (string Key, string Name, string Path) What => what;
    public string Name => what.Name;
    /// Null, or an empty tip would show.
    public string? Path => what.Path.Length > 0 ? what.Path : null;
    public bool IsChosen
    {
        get => chosen.Contains(what.Key);
        set
        {
            if (value ? !chosen.Add(what.Key) : !chosen.Remove(what.Key)) return;
            Changed();
            changed();
        }
    }
    public void Look() => Changed(nameof(IsChosen));
}
