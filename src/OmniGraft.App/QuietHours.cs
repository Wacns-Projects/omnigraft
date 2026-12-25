namespace OmniGraft.App;

internal enum HeldKind { Resets, RunsOut, Expires, FirstExpires }

/// <summary>A time that a notification names after its text.</summary>
internal sealed record HeldTime(HeldKind Kind, DateTimeOffset At)
{
    /// As it reads now. What was still to come at first can be over since then.
    public string Text(DateTimeOffset first, DateTimeOffset now)
    {
        var over = At <= now && At > first;
        return Kind switch
        {
            HeldKind.RunsOut => over ? $"At that pace, it was to run out about {Wording.At(At, now)}." : $"At this pace, it runs out about {Wording.When(At, now)}.",
            HeldKind.Expires => over ? "It has expired since." : $"It expires {Wording.When(At, now)}.",
            HeldKind.FirstExpires => over ? "The first has expired since." : $"The first expires {Wording.When(At, now)}.",
            _ => over ? "It has reset since." : Wording.Resets(At, now) + ".",
        };
    }
}

/// <summary>A notification that was held back, in quiet hours or because OmniGraft was in front. Its times are kept apart, because "tomorrow" is another day after midnight.</summary>
internal sealed record HeldNotice(DateTimeOffset At, string Title, string Text, IReadOnlyList<HeldTime>? Times = null, Place About = Place.Accounts, bool InFront = false,
    OmniGraft.Core.Provider? App = null, string? Name = null, string? Key = null)
{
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
    public int Count => settings.Held.Count + brief.Count;
    public int CountInFront => settings.Held.Count(h => h.InFront);
    /// Whether the person is using a window of OmniGraft. Only asked for notifications about limits, which can be seen there.
    public Func<bool> IsInFront { get; init; } = () => false;
    public bool IsLooking => settings.QuietInFront && IsInFront();
    /// What the quiet hours held doesn't wait any longer for that.
    private bool Waits => IsOn || settings.Held.Concat(brief).All(h => h.InFront && (now() - h.At).Duration() < InFrontAtMost) && IsLooking;

    /// Whether it was held back. With keep, it is among the settings, which the caller saves.
    public bool Hold(string title, string text, bool keep, IReadOnlyList<HeldTime>? times = null, Place about = Place.Accounts, bool aboutLimit = false, OmniGraft.Core.Provider? app = null, string? name = null, string? key = null)
    {
        var quiet = IsOn;
        if (!quiet && !(aboutLimit && IsLooking)) return false;
        var list = keep ? settings.Held : brief;
        list.Add(new(now(), title, text, times, about, !quiet, app, name, key));
        if (list.Count > Most) list.RemoveAt(0);
        return true;
    }

    /// Where to read more about what Next gave last. Accounts when that is about several things.
    public Place NextWasAbout { get; private set; }

    /// The next notification for what was held, with as much as fits in one. Null when there is none, or it is still quiet.
    public (string Title, string Text)? Next()
    {
        if (Count == 0 || Waits) return null;
        var all = settings.Held.Concat(brief).OrderBy(h => h.At).ToList();
        var taken = new List<HeldNotice>();
        var text = "";
        foreach (var held in all)
        {
            var line = $"{Wording.Capital(Wording.At(held.At, now()))}: {(all.Count == 1 ? "" : held.Heading + ". ")}{held.Worded(now())}";
            if (taken.Count > 0 && text.Length + line.Length + 1 > Fits) break;
            text += (taken.Count > 0 ? "\n" : "") + line;
            taken.Add(held);
        }
        NextWasAbout = taken.Select(h => h.About).Distinct().ToList() is [var one] ? one : Place.Accounts;
        foreach (var held in taken) if (!settings.Held.Remove(held)) brief.Remove(held);
        return (all.Count == 1 ? all[0].Heading : taken.All(h => h.InFront) ? "While you used OmniGraft" : taken.Any(h => h.InFront) ? "Held back for you" : "In your quiet hours", text);
    }
}
