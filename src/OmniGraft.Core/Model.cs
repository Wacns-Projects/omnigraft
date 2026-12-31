using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// A new one goes to the end, and into NewerApps, as older versions refuse a whole list with an app they don't know.
[JsonConverter(typeof(JsonStringEnumConverter<Provider>))]
public enum Provider { Claude, ChatGpt, Antigravity, Kimi, Grok }

/// <summary>One account. The built-in default account has no folders: it is the
/// vendor's own profile, which OmniGraft opens but never writes to.</summary>
public sealed record Account
{
    public const string DefaultName = "default";

    public required Provider Provider { get; init; }
    public required string Name { get; init; }
    /// The folder passed as --user-data-dir. Null for the default account.
    public string? DataDir { get; init; }
    /// CODEX_HOME, CLAUDE_CONFIG_DIR or, for Antigravity, the home folder.
    public string? HomeDir { get; init; }
    /// The data folder belongs to another tool, so it is never deleted.
    public bool Imported { get; init; }
    /// The entry in another tool's list that this account was made from.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Source { get; init; }
    public DateTimeOffset Created { get; init; }
    /// Whether OmniGraft made the name from an email address, or a part of one. An assistant doesn't get such a name.
    /// Null for an account from before this was noted, or changed by an older version since.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? NameFromEmail { get; init; }

    /// The person's own words, to find the account by. The group is the first of the tags, and MoreTags has the others, one on each line.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Group { get; init; }
    /// Text and not a list, so that two readings of an account are equal. AccountTags says why it isn't saved here.
    [JsonIgnore] public string? MoreTags { get; init; }
    [JsonIgnore] public IReadOnlyList<string> Tags => AccountTags.Of(Group, MoreTags);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Note { get; init; }
    /// What the person chose for its square, one of AccountMarks. AccountMarks says why they aren't saved here.
    [JsonIgnore] public string? Initials { get; init; }
    [JsonIgnore] public string? Colour { get; init; }
    /// Where the picture is that the person chose for it, one of AccountPictures.
    [JsonIgnore] public string? Picture { get; init; }
    /// Its usage isn't checked.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Paused { get; init; }
    /// The sign-in its limits are read with, one of LimitSource. Null, or a word from a newer version, means automatic.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ReadFrom { get; init; }

    /// Another tool's folder that is only read, to show the limits of the sign-in in it. Nothing opens it or writes there.
    /// DataDir and HomeDir are both that folder.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool LimitsOnly { get; init; }

    /// A folder that the person made for a second account and chose here. It is opened like any other, and never deleted, moved, cleaned or made anew.
    /// DataDir and HomeDir are both that folder. Nothing more is saved, so that an older version, which drops what it doesn't know, keeps it safe too.
    [JsonIgnore] public bool IsPersonsFolder => this is { Imported: true, LimitsOnly: false, IsPlace: false, IsExport: false, DataDir: { } data, HomeDir: { } home }
        && (InPersonsHome || !AppParts.HasDesktop(Provider) && data.Equals(home, StringComparison.OrdinalIgnoreCase));
    /// The same for an app that has a window too: HomeDir is the person's folder, and DataDir one of ours for the window. An older version drops this, and then takes neither folder for its own.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool InPersonsHome { get; init; }
    public static string FolderStays => Phrase.Of("You made the folder of this account yourself, so OmniGraft never deletes it. Remove the account without its files, and delete the folder yourself if you want.");

    /// Only a folder whose tokens are counted, from TokenChoices.Places.
    [JsonIgnore] public bool IsPlace { get; init; }
    /// Only the records of an opened export, from Exports. Its conversations are listed, and nothing else is done with it.
    [JsonIgnore] public bool IsExport { get; init; }
    [JsonIgnore] public bool IsDefault => DataDir is null;

    /// Why nothing but a reading is done with a folder that is LimitsOnly.
    public static string OnlyRead => Phrase.Of("OmniGraft only shows the limits of this account. Its folder belongs to another tool, so OmniGraft doesn't open it, sign in there or change anything in it.");
    public void RefuseIfOnlyRead() { if (LimitsOnly) throw new GraftException(OnlyRead); }

    public static Account Default(Provider provider) => new() { Provider = provider, Name = DefaultName };
}

/// <summary>The two sign-ins a Claude account can have. Words and not an enum, because one that
/// isn't known would make the whole account list unreadable.</summary>
public static class LimitSource
{
    public const string App = "app", Command = "command";

    /// Null for anything else.
    public static string? Known(string? source) => source is App or Command ? source : null;

    /// Whose sign-in was used. The two can belong to different people, so it is named whenever it isn't the usual one
    /// or the person chose. Otherwise null.
    public static string? ToName(string? source, string? chosen) => source switch
    {
        Command => "Claude Code",
        App when Known(chosen) is not null => Phrase.Of("the Claude app"),
        _ => null,
    };
}

/// <summary>How to start a program as an account. A null value removes a variable.</summary>
public sealed record LaunchPlan(string Exe, IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string?> Environment, string? AppUserModelId = null);

/// <summary>A usage limit, as the percentage left. Window is how long it runs from one reset to the next.
/// Extra means it covers only one kind of work, so the account is still of use without it.</summary>
public sealed record Limit(string Name, double Remaining, DateTimeOffset? Resets, TimeSpan? Window = null, bool Extra = false)
{
    /// The model, group of models or kind of work it is for, as the service calls it. Null when the service names none.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Covers { get; init; }
}

/// <summary>An amount in a currency such as USD. Without one it is in the service's own credits.</summary>
public sealed record Money(decimal Amount, string? Currency);

/// <summary>What is paid beyond the plan: spent and allowed this month, and bought but not used yet.</summary>
public sealed record Spending(Money? Spent = null, Money? Allowed = null, Money? Balance = null, bool Unlimited = false);

/// <summary>What a service says about an account's usage. Plan and the rest are null when it doesn't say.</summary>
public sealed record UsageReport(IReadOnlyList<Limit> Limits, string? Plan = null, SavedResets? SavedResets = null)
{
    public Spending? Spending { get; init; }
    /// How many saved resets the service said there are. Unlike SavedResets, it tells none from not known.
    public int? SavedCount { get => savedCount ?? SavedResets?.Count; init => savedCount = value; }
    private readonly int? savedCount;
    /// Why the service stopped the account, when that isn't one of its limits.
    public string? Stopped { get; init; }
    /// The names of general limits that came without a figure that can be read.
    public IReadOnlyList<string> Unread { get; init; } = [];
    /// When the figures were true, for an app that only wrote them down when it was used. Null for an answer of just now.
    public DateTimeOffset? AsOf { get; init; }
    /// The sign-in it was read with, one of LimitSource. Null when the app has only one.
    public string? Source { get; init; }
    /// A mark of the organisation they are for, as in Figures. Null when the sign-in doesn't say.
    public string? Who { get; init; }
    /// The Claude sign-in it was really read with, as another one can have come meanwhile.
    public ClaudeLogin? ReadAs { get; init; }
    /// The same for two entries that use up one allowance. Never shown, and only a mark of it is saved.
    public string? Allowance { get; init; }
    public bool? IsTeam => Plan is null ? null : TeamPlan(Plan);

    /// By the names Usage gives. Edu isn't one: the name doesn't say whose account it is.
    public static bool TeamPlan(string plan) => plan is "Team" or "Business" or "Enterprise";
}

/// <summary>Resets the person can still use by hand in ChatGPT, and when the first of them expires.</summary>
public sealed record SavedResets(int Count, DateTimeOffset? FirstExpires);

/// <summary>Something the person can act on; shown without a stack trace.</summary>
public class GraftException(string message) : Exception(message);

/// <summary>One of OmniGraft's own files was read, and what is in it is wrong. One that only can't be opened now is no such file.</summary>
public sealed class DamagedException(string message, params IReadOnlyList<string> files) : GraftException(message)
{
    public IReadOnlyList<string> Files => files;
}

/// <summary>The service answered, and doesn't let this account's limits be read. Asking again soon changes nothing. Code is its short name for the reason, never a sentence.</summary>
public class RefusedException(string message, string? code = null) : GraftException(message)
{
    public string? Code => code;
}

/// <summary>The service says that this account's subscription hasn't been paid.</summary>
public sealed class UnpaidException(string message, string? code = null) : RefusedException(message, code);

/// <summary>The service wants no more questions for a while. Wait is null when it didn't say how long.</summary>
public sealed class BusyException(string message, TimeSpan? wait) : GraftException(message)
{
    public TimeSpan? Wait => wait;
}

public static class Providers
{
    public static string Label(Provider p) => p switch
    {
        Provider.Claude => "Claude",
        Provider.ChatGpt => "ChatGPT",
        Provider.Antigravity => "Antigravity",
        Provider.Kimi => "Kimi",
        _ => "Grok",
    };

    public static string Key(Provider p) => p.ToString().ToLowerInvariant();

    public static Provider Parse(string text) => text.ToLowerInvariant() switch
    {
        "claude" => Provider.Claude,
        "chatgpt" or "codex" or "openai" => Provider.ChatGpt,
        "antigravity" or "agy" => Provider.Antigravity,
        "kimi" => Provider.Kimi,
        "grok" => Provider.Grok,
        _ => throw new GraftException(Phrase.Of($"Unknown app '{text}'. Use claude, chatgpt, antigravity, kimi or grok.")),
    };
}
