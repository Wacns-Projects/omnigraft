using System.Globalization;
using System.Text.RegularExpressions;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Text shown to the person that depends on numbers or times.</summary>
internal static partial class Wording
{
    /// Inside a sentence. Without the processor at the first look, as that takes two.
    public static string Needs(ProgramUse use) => use.Processor switch
    {
        null => Phrase.Of($"{StorageModel.Size(use.Memory)} of memory"),
        < 1 => Phrase.Of($"{StorageModel.Size(use.Memory)} of memory and less than 1% of the processor"),
        var share => Phrase.Of($"{StorageModel.Size(use.Memory)} of memory and {Math.Round(share.Value).ToString("0", Numbers.Of())}% of the processor"),
    };

    public static string Left(double remaining) => remaining <= 0 ? Phrase.Of("None left") : Phrase.Of($"{Figure(remaining, false)} left");
    public static string Used(double remaining) => remaining <= 0 ? Phrase.Of("All used") : Phrase.Of($"{Figure(remaining, true)} used");

    /// The same as a part of a sentence. Another language can need other words or letters there.
    public static string Within(double remaining, bool used) => remaining <= 0 ? (used ? Phrase.Of("all used", "inside a sentence") : Phrase.Of("none left", "inside a sentence"))
        : used ? Phrase.Of($"{Figure(remaining, true)} used", "inside a sentence") : Phrase.Of($"{Figure(remaining, false)} left", "inside a sentence");

    /// What is left is rounded down and what is used up, so that a limit never looks better than it is, and "none" is only said when it is so.
    public static string Figure(double remaining, bool used) => remaining switch
    {
        <= 0 => used ? "100%" : "0%",
        < 1 => used ? ">99%" : "<1%",
        _ => $"{(used ? 100 - Math.Floor(Math.Min(remaining, 100)) : Math.Floor(Math.Min(remaining, 100))):0}%",
    };

    public static string Resets(DateTimeOffset? resets, DateTimeOffset now, CultureInfo? culture = null) =>
        resets is not { } at ? "" : at <= now ? Phrase.Of("Resets now") : Phrase.Of($"Resets {When(at, now, culture)}");

    /// Nothing or a zero would look like an answer. A window that nobody has used yet hasn't started.
    public static string NoReset(double remaining) => remaining >= 100 ? Phrase.Of("Starts when used") : Phrase.Of("Reset time unknown");

    public static string ResetsIn(DateTimeOffset? resets, DateTimeOffset now)
    {
        if (resets is not { } at) return "";
        var left = at - now;
        return left <= TimeSpan.Zero ? Phrase.Of("Resets now")
            : left < TimeSpan.FromMinutes(1) ? Phrase.Of("Resets in under a minute")
            : left < TimeSpan.FromHours(1) ? Phrase.Of($"Resets in {left.Minutes} min")
            : left < TimeSpan.FromDays(1) ? Phrase.Of($"Resets in {left.Hours} h {left.Minutes} min")
            : Phrase.Of($"Resets in {left.Days} d {left.Hours} h");
    }

    /// How long it still is until then, for a sentence or a list.
    public static string In(DateTimeOffset at, DateTimeOffset now)
    {
        var left = at - now;
        return left < TimeSpan.FromMinutes(1) ? Phrase.Of("in under a minute")
            : left < TimeSpan.FromHours(1) ? Phrase.Of($"in {left.Minutes} min")
            : left < TimeSpan.FromDays(1) ? Phrase.Of($"in {left.Hours} h {left.Minutes} min")
            : Phrase.Of($"in {left.Days} d {left.Hours} h");
    }

    public static string Version(ClaudeVersions? claude) => claude is null ? ""
        : claude.Waiting is { } waits ? Phrase.Of($"Version {ClaudeVersions.Short(claude.Installed)}. Claude has downloaded {ClaudeVersions.Short(waits)} and installs it when it restarts.") : Phrase.Of($"Version {ClaudeVersions.Short(claude.Installed)}");

    /// How long a limit runs, in the largest unit that fits. Empty when that isn't known.
    public static string Length(TimeSpan? length)
    {
        if (length is not { TotalMinutes: >= 1 } time) return "";
        if (time.Ticks % TimeSpan.TicksPerDay == 0) return Phrase.Count(time.Days, $"1 day", $"{Plain(time.Days):count} days", "how long a limit runs");
        if (time.Ticks % TimeSpan.TicksPerHour == 0) return Phrase.Count((long)time.TotalHours, $"1 hour", $"{Plain((long)time.TotalHours):count} hours", "how long a limit runs");
        var minutes = (long)Math.Round(time.TotalMinutes);
        return Phrase.Count(minutes, $"1 minute", $"{Plain(minutes):count} minutes", "how long a limit runs");
    }

    /// A number in a sentence without marks between thousands.
    public static string Plain(long number) => $"{number}";

    /// The name of a limit as it is shown. Those that a service or OmniGraft gives stay English in the code, as choices, notifications and files go by them. One that the person gave stays as it is.
    public static string LimitName(string name) => Phrase.Book is null ? Capital(name) : name switch
    {
        "Weekly" => Phrase.Of("Weekly", "a limit"),
        "Monthly" => Phrase.Of("Monthly", "a limit"),
        "Usage" => Phrase.Of("Usage", "a limit"),
        "Personal spending" => Phrase.Of("Personal spending", "a limit"),
        "Other" => Phrase.Of("Other", "a limit"),
        _ => Lasting(name) ?? Capital(name),
    };

    /// The same inside a sentence.
    public static string LimitWithin(string name) => name switch
    {
        "Weekly" => Phrase.Of("weekly", "a limit"),
        _ when Phrase.Book is null => name,
        "Monthly" => Phrase.Of("Monthly", "a limit inside a sentence"),
        "Usage" => Phrase.Of("Usage", "a limit inside a sentence"),
        "Personal spending" => Phrase.Of("Personal spending", "a limit inside a sentence"),
        "Other" => Phrase.Of("Other", "a limit inside a sentence"),
        _ => Lasting(name) ?? name,
    };

    /// “5-hour”, “Opus weekly”, “Code review 5-hour” or “Code review usage”, as Usage makes them.
    private static string? Lasting(string name)
    {
        if (LimitLength().Match(name) is not { Success: true } its) return null;
        var (of, length) = (its.Groups["of"].Value, its.Groups["length"].Value);
        if (of == "Other") of = Phrase.Of("Other", "a limit");
        if (its.Groups["use"].Success) return Phrase.Of($"{of} usage", "a limit");
        var said = its.Groups["unit"].Value switch
        {
            "day" => Phrase.Of($"{length}-day", "a limit"),
            "hour" => Phrase.Of($"{length}-hour", "a limit"),
            "minute" => Phrase.Of($"{length}-minute", "a limit"),
            _ => null,
        };
        return said is null ? Phrase.Of($"{of} weekly", "a limit") : of.Length == 0 ? said : Phrase.Of($"{of} {said}", "a limit of one kind of work");
    }
    [GeneratedRegex(@"^(?:(?<of>.+) )?(?<length>\d+)-(?<unit>day|hour|minute)$|^(?<of>.+) (?:weekly|(?<use>usage))$")] private static partial Regex LimitLength();

    /// Two names or more, in one text.
    public static string And(IEnumerable<string> names) => names.DefaultIfEmpty("").Aggregate((all, next) => Phrase.Of($"{all} and {next}"));

    /// Dates as the date boxes show and read them: in the Gregorian calendar, also where Windows uses another one. Times with them have the chosen clock.
    public static DateTimeFormatInfo Dates => ClockTime.Chosen(Gregorian);

    private static DateTimeFormatInfo Gregorian
    {
        get
        {
            var culture = CultureInfo.CurrentCulture;
            if (culture.Calendar is GregorianCalendar) return culture.DateTimeFormat;
            var calendar = culture.OptionalCalendars.OfType<GregorianCalendar>().OrderBy(c => c.CalendarType != GregorianCalendarTypes.Localized).FirstOrDefault();
            var dates = (DateTimeFormatInfo)(calendar is null ? CultureInfo.InvariantCulture : culture).DateTimeFormat.Clone();
            dates.Calendar = calendar ?? new GregorianCalendar();
            return dates;
        }
    }

    /// On the clock here at that time, which may be on the other side of a daylight saving change.
    internal static DateTimeOffset Here(DateTimeOffset time, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        return time.ToOffset(now.Offset + zone.GetUtcOffset(time) - zone.GetUtcOffset(now));
    }

    /// A time still to come: the clock, with the day when that isn't today.
    public static string When(DateTimeOffset at, DateTimeOffset now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        at = Here(at, now);
        var time = ClockTime.Text(at, culture);
        return (at.Date - now.Date).Days switch
        {
            0 => time,
            1 => Phrase.Of($"tomorrow {time}"),
            // A weekday a full week away would read as today.
            < 7 => $"{at.ToString("ddd", culture)} {time}",
            _ => at.ToString("M", culture),
        };
    }

    /// A time that was planned, which can be over by now.
    public static string Due(DateTimeOffset at, DateTimeOffset now) => at > now ? When(at, now) : At(at, now);

    /// A day, with the year when that isn't this one.
    public static string Day(DateTimeOffset at, DateTimeOffset now, CultureInfo? culture = null)
    {
        return Day(DateOnly.FromDateTime(Here(at, now).DateTime), DateOnly.FromDateTime(now.DateTime), (culture ?? CultureInfo.CurrentCulture).DateTimeFormat);
    }

    public static string Day(DateOnly day, DateOnly today, DateTimeFormatInfo dates)
    {
        var at = day.ToDateTime(default);
        // Some calendars end within this century, and would refuse the date.
        if (at < dates.Calendar.MinSupportedDateTime || at > dates.Calendar.MaxSupportedDateTime) return at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // Without the day of the week, where the language has such a form.
        return at.ToString(day.Year == today.Year ? "M" : dates.GetAllDateTimePatterns('D').FirstOrDefault(p => !p.Contains("ddd")) ?? "D", dates);
    }

    /// Never says that a plan has ended: the saved date is more likely to be an old one.
    public static string Paid(PaidUntil? paid, DateTimeOffset now, CultureInfo? culture = null)
    {
        // Nobody pays ten years ahead, so that date isn't one.
        if (paid is not { Until: var until } || until > now.AddYears(10)) return "";
        var (over, day) = (until <= now, Day(until, now, culture));
        var text = paid.Checked is not { } seen ? Phrase.Of($"Paid until {day}, but this may be old")
            : over || now - seen > TimeSpan.FromDays(7) ? Phrase.Of($"Paid until {day}, as ChatGPT said on {Day(seen, now, culture)}") : Phrase.Of($"Paid until {day}");
        return over ? $"{text}. {Phrase.Of("It may have renewed since.")}" : text;
    }

    /// Which of a Claude account's two sign-ins its limits come from, or nothing when that is the usual one.
    public static string ReadWith(string? source, string? chosen) =>
        LimitSource.ToName(source, chosen) is null ? "" : source == LimitSource.App ? Phrase.Of("Read with the Claude app’s sign-in.") : Phrase.Of("Read with Claude Code’s sign-in.");

    /// When something was read: the time, with the day when that wasn't today.
    public static string At(DateTimeOffset time, DateTimeOffset now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        time = Here(time, now);
        var clock = ClockTime.Text(time, culture);
        return (now.Date - time.Date).Days switch
        {
            0 => clock,
            1 => Phrase.Of($"yesterday {clock}"),
            _ => $"{time.ToString("M", culture)} {clock}",
        };
    }

    /// Three figures at most, so that amounts can be compared at a glance.
    public static string Tokens(long count, CultureInfo? culture = null)
    {
        var (size, unit) = count switch { >= 999_500_000 => (1e9, " B"), >= 999_500 => (1e6, " M"), >= 1000 => (1e3, " K"), _ => (1.0, "") };
        var number = count / size;
        return number.ToString(unit == "" || number >= 99.95 ? "0" : number >= 9.995 ? "0.#" : "0.##", Numbers.Of(culture)) + unit;
    }

    /// A number as it was typed, or null when it isn't one or could be two.
    public static double? Number(string text, CultureInfo? culture = null) => Numbers.Read(text, culture).Value;

    /// In US dollars, as the price lists are.
    public static string Dollars(double amount, CultureInfo? culture = null) => amount is > 0 and < 0.01 ? "<$0.01"
        : (amount < 0 ? "-$" : "$") + Math.Abs(amount).ToString(Math.Abs(amount) >= 1000 ? "N0" : "N2", Numbers.Of(culture));

    /// An estimated cost, in the currency the person chose. Some currencies run into millions, which are shortened as tokens are.
    public static string Cost(double dollars, TokenChoices choices, CultureInfo? culture = null)
    {
        if (choices.IsInDollars) return Dollars(dollars, culture);
        var amount = choices.Convert(dollars);
        return (amount is > 0 and < 0.01 ? "<" + 0.01.ToString("N2", Numbers.Of(culture))
            : amount >= 999_500 ? Tokens((long)amount, culture)
            : amount.ToString(Math.Abs(amount) >= 1000 ? "N0" : "N2", Numbers.Of(culture))) + " " + choices.Currency;
    }

    /// Credits have no currency.
    public static string Money(Money money, CultureInfo? culture = null)
    {
        var amount = money.Amount.ToString(money.Currency is null && money.Amount == Math.Truncate(money.Amount) ? "N0" : "N2", Numbers.Of(culture));
        return money.Currency switch { null => amount, "USD" => "$" + amount, var currency => $"{amount} {currency}" };
    }

    public static IEnumerable<string> Spending(Spending? spending, CultureInfo? culture = null)
    {
        if (spending is null) yield break;
        if (spending.Unlimited) yield return Phrase.Of("Credits: unlimited.");
        if (spending.Spent is { } spent)
            yield return spending.Allowed is { } allowed ? Phrase.Of($"Extra usage this month: {Money(spent, culture)} of {Money(allowed, culture)} spent.") : Phrase.Of($"Extra usage this month: {Money(spent, culture)} spent.");
        if (spending.Balance is { } balance) yield return Phrase.Of($"Credits left: {Money(balance, culture)}.");
    }

    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
}
