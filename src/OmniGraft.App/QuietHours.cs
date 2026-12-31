using OmniGraft.Core;

namespace OmniGraft.App;

internal enum HeldKind { Resets, RunsOut, Expires, FirstExpires, WasDue, SignInEnds }

/// <summary>A time that a notification names after its text.</summary>
internal sealed record HeldTime(HeldKind Kind, DateTimeOffset At)
{
    /// As it reads now. What was still to come at first can be over since then.
    public string Text(DateTimeOffset first, DateTimeOffset now)
    {
        var over = At <= now && At > first;
        return Kind switch
        {
            HeldKind.RunsOut => over ? Phrase.Of($"At that pace, it was to run out about {Wording.At(At, now)}.") : Phrase.Of($"At this pace, it runs out about {Wording.When(At, now)}."),
            HeldKind.Expires => over ? Phrase.Of("It has expired since.") : Phrase.Of($"It expires {Wording.When(At, now)}."),
            HeldKind.FirstExpires => over ? Phrase.Of("The first has expired since.") : Phrase.Of($"The first expires {Wording.When(At, now)}."),
            HeldKind.SignInEnds => over ? Phrase.Of("It has ended since, unless you signed in again.") : Phrase.Of($"It ends {Wording.When(At, now)}. Using it doesn’t extend it, so sign in again before."),
            HeldKind.WasDue => Phrase.Of($"The reset was due {Wording.Due(At, now)}."),
            _ => over ? Phrase.Of("It has reset since.") : Wording.Resets(At, now) + ".",
        };
    }
}

/// <summary>Whose figures were read, as marks, and with which sign-in.</summary>
internal sealed record ReadOf(string? Who, OmniGraft.Core.ClaudeLogin? ReadAs, string? Source);

/// <summary>The limits of an account that a notification says are back. Group is the group of models they are for, or null for all. IsExtra is when it is about a single model only.</summary>
internal sealed record CameBack(OmniGraft.Core.AccountLink Whose, IReadOnlyList<string> Limits, string? Group, bool IsExtra, ReadOf Of);

/// <summary>A notification that was held back, in quiet hours or because OmniGraft was in front. Its times are kept apart, because "tomorrow" is another day after midnight.</summary>
internal sealed record HeldNotice(DateTimeOffset At, string Title, string Text, IReadOnlyList<HeldTime>? Times = null, Place About = Place.Accounts, bool InFront = false,
    OmniGraft.Core.Provider? App = null, string? Name = null, string? Key = null)
{
    public CameBack? Back { get; init; }
    /// Only one about a limit goes to a messaging service. That of an agent can name a conversation.
    public bool IsLimit { get; init; }
    public string Worded(DateTimeOffset now) => string.Join(" ", (Times ?? []).Select(t => t.Text(At, now)).Prepend(Shown));
    /// The text begins with the name of its account, if it has one. It is kept with the real one, as the names may be shown again by then.
    private string Shown => App is { } app && Name is { } name && Text.StartsWith(name + ":", StringComparison.Ordinal) ? HiddenNames.Name(app, name, Key) + Text[name.Length..] : HiddenNames.Notice(Text);
    public string Heading => App is null ? HiddenNames.Own(Title) : Title;
}

/// <summary>Holds notifications back in the hours the person chose, and hands them over afterwards. Used from the UI thread only.</summary>
internal sealed class QuietHours(Settings settings, Func<DateTimeOffset> now)
{
    /// Windows shows 255 characters.
    private const int Fits = 250;
    private const int Most = 100;
    /// Somebody who left the PC with OmniGraft in front still hears of it.
    private static readonly TimeSpan InFrontAtMost = TimeSpan.FromMinutes(5);
    /// Those that mean nothing after a restart, or whose text shouldn't be saved, as it can name a conversation.
    private readonly List<HeldNotice> brief = [];

    /// Two equal times are no hours at all, or nothing would ever be shown.
    public static bool Covers(int from, int to, TimeSpan time) => time.TotalMinutes is var at && (from <= to ? at >= from && at < to : at >= from || at < to);
    public bool IsOn => settings.QuietAtNight && Covers(settings.QuietFrom, settings.QuietTo, now().TimeOfDay);
    /// One of an app that was muted since then isn't told any more, unless it is on again by then. Nor is one that isn't true by then.
    /// Null when that can't be told yet, so it stays.
    private bool? Comes(HeldNotice held) => held.App is { } app && settings.MutedApps.Contains(app) ? false : IsStillTrue(held);
    public Func<HeldNotice, bool?> IsStillTrue { get; init; } = _ => true;
    private IEnumerable<HeldNotice> Coming => settings.Held.Concat(brief).Where(h => Comes(h) == true);
    private IEnumerable<HeldNotice> Kept => settings.Held.Concat(brief).Where(h => Comes(h) != false);
    public int Count => Kept.Count();
    /// Some are only in memory, so a restart would lose them.
    public bool HoldsBriefly => brief.Any(h => Comes(h) != false);
    public int CountInFront => Kept.Count(h => h.InFront);
    /// Whether the person is using a window of OmniGraft. Only asked for notifications about limits, which can be seen there.
    public Func<bool> IsInFront { get; init; } = () => false;
    public bool IsLooking => settings.QuietInFront && IsInFront();
    /// What the quiet hours held doesn't wait any longer for that.
    private bool Waits => IsOn || Coming.All(h => h.InFront && (now() - h.At).Duration() < InFrontAtMost) && IsLooking;

    /// Whether it was held back. With keep, it is among the settings, which the caller saves.
    public bool Hold(string title, string text, bool keep, IReadOnlyList<HeldTime>? times = null, Place about = Place.Accounts, bool aboutLimit = false, OmniGraft.Core.Provider? app = null, string? name = null, string? key = null, CameBack? back = null)
    {
        var quiet = IsOn;
        if (!quiet && !(aboutLimit && IsLooking)) return false;
        var list = keep ? settings.Held : brief;
        list.Add(new(now(), title, text, times, about, !quiet, app, name, key) { Back = back, IsLimit = aboutLimit });
        if (list.Count > Most) list.RemoveAt(0);
        return true;
    }

    /// What was held under one of these titles is no news any more.
    public void Drop(params string[] titles) => brief.RemoveAll(h => titles.Contains(h.Title));

    /// Where to read more about what Next gave last. Accounts when that is about several things.
    public Place NextWasAbout { get; private set; }
    /// What it says came back. Null when it is about several things.
    public CameBack? NextBack { get; private set; }
    /// Those of them that are about limits.
    public IReadOnlyList<HeldNotice> NextLimits { get; private set; } = [];
    /// Writes its text again, with the names of accounts as they are by then.
    public Func<string> NextWords { get; private set; } = () => "";

    /// The next notification for what was held, with as much as fits in one. Null when there is none, or it is still quiet.
    public (string Title, string Text)? Next()
    {
        if (Waits) return null;
        var all = Coming.OrderBy(h => h.At).ToList();
        settings.Held.RemoveAll(h => Comes(h) == false);
        brief.RemoveAll(h => Comes(h) == false);
        if (all.Count == 0) return null;
        var taken = new List<HeldNotice>();
        var text = "";
        var at = now();
        string Line(HeldNotice held) => $"{Wording.Capital(Wording.At(held.At, at))}: {(all.Count == 1 ? "" : held.Heading + ". ")}{held.Worded(at)}";
        foreach (var held in all)
        {
            var line = Line(held);
            if (taken.Count > 0 && text.Length + line.Length + 1 > Fits) break;
            text += (taken.Count > 0 ? "\n" : "") + line;
            taken.Add(held);
        }
        NextWords = () => string.Join("\n", taken.Select(Line));
        NextBack = all.Count == 1 ? all[0].Back : null;
        NextLimits = [.. taken.Where(h => h.IsLimit)];
        NextWasAbout = taken.Select(h => h.About).Distinct().ToList() is [var one] ? one : Place.Accounts;
        foreach (var held in taken) if (!settings.Held.Remove(held)) brief.Remove(held);
        return (all.Count == 1 ? all[0].Heading : taken.All(h => h.InFront) ? Phrase.Of("While you used OmniGraft") : taken.Any(h => h.InFront) ? Phrase.Of("Held back for you") : Phrase.Of("In your quiet hours"), text);
    }
}
