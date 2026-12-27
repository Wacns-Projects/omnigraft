using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OmniGraft.Core;

/// <summary>How a line looks beside its words. None of them says anything that the words don't say too.</summary>
internal enum Shade { None, Title, Chosen, Quiet, Low, Soon }

internal readonly record struct ScreenLine(string Text, Shade Shade = Shade.None);

/// <summary>An account as it was found last. IsOpen is null while that isn't known.</summary>
internal sealed record ScreenAccount(Account Account, bool? IsOpen = null, string? Email = null, LastReading? Reading = null, string? Problem = null, bool WasAsked = false)
{
    /// The others that certainly use up the same limits.
    public IReadOnlyList<Account> SharesWith { get; init; } = [];
}

internal enum Do { Quit, Open, Close, Web, Refresh, Set, LookForUpdate, InstallUpdate, Add, Rename, Tags, Note, MoveUp, MoveDown }

/// <summary>What the person asked for. IsSure after a question about it was answered with yes.</summary>
internal sealed record ScreenWork(Do Do, Account? Account = null, string Text = "", string Value = "", bool IsSure = false);

/// <summary>The full-screen view without a terminal: takes keys and news, and hands back what to do and what to show.
/// Its own words are plain ASCII, as an older console has no others.</summary>
internal sealed partial class ScreenModel
{
    public const int LeastWidth = 60, LeastHeight = 16;
    private enum Page { Accounts, Settings, Help }
    private sealed record Typing(string Label, string Text, Func<string, ScreenWork?> Use);

    private Page page;
    private IReadOnlyList<ScreenAccount> all = [];
    private JsonObject own = [];
    /// Names are hidden until the settings could be read.
    private bool isTooSmall, isKnown, hidesNow, showsDetails = true, wasListed;
    private int at, setting, helpFrom;
    private (string Text, ScreenWork Work)? question;
    private Typing? typing;
    private string message = "Reading the accounts...";
    private bool isProblem;
    /// Also asked for by the one that does the work, on another thread.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Provider, string), int> numbers = new();

    /// What goes on now, as only one thing does at a time.
    public ScreenWork? Busy { get; private set; }
    public bool IsTyping => typing is not null;
    public bool HidesNames => !isKnown || hidesNow || Is("hide-names");
    public bool HidesEmails => HidesNames || Is("hide-emails");
    private bool Is(string name) => SettingTable.Find(name)!.In(own).Word == "on";
    private int Level(string name) => int.TryParse(SettingTable.Find(name)!.In(own).Word, out var level) ? level : 0;
    private Setting Chosen => SettingTable.All[setting];
    private ScreenAccount? Its => all.Count == 0 ? null : all[at];

    // News

    /// Null when they can't be read, which hides all names.
    public void Take(JsonObject? settings)
    {
        var hid = HidesNames;
        (own, isKnown) = (settings ?? own, settings is not null);
        // From now on what was saved says it.
        if (Is("hide-names")) hidesNow = false;
        if (HidesNames && !hid) Cover();
    }

    /// What was said or asked before can have a name in it.
    private void Cover() { (typing, question) = (null, null); Say(""); }

    public void Take(IReadOnlyList<ScreenAccount> accounts)
    {
        var before = Its?.Account;
        all = [.. accounts.OrderBy(a => a.Account.Provider)];
        foreach (var account in all.Select(a => a.Account).Where(a => !a.IsDefault).OrderBy(a => a.Created).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
            if (!numbers.ContainsKey(Key(account))) numbers[Key(account)] = numbers.Keys.Count(k => k.Item1 == account.Provider) + 1;
        // By its folder, as it can have another name or place now.
        if (before is not null) at = all.ToList().FindIndex(a => Key(a.Account) == Key(before)) is >= 0 and var its ? its : at;
        at = Math.Clamp(at, 0, Math.Max(0, all.Count - 1));
        if (!wasListed) (wasListed, message) = (true, "");
    }

    public static (Provider, string) Key(Account account) => (account.Provider, (account.DataDir ?? account.HomeDir ?? account.Name).ToUpperInvariant());

    public void Begin(ScreenWork work, string says) { Busy = work; Say(says); }
    public void End() => Busy = null;
    public void Say(string text, bool isProblem = false) => (message, this.isProblem) = (text, isProblem);
    public void Ask(string text, ScreenWork work) => question = (text, work);

    /// As in the window: the oldest is the first of its app, and the app's own account has no name to hide.
    public string Name(Account account) => account.IsDefault ? Account.DefaultName : HidesNames ? $"{Providers.Label(account.Provider)} {numbers.GetValueOrDefault(Key(account))}" : account.Name;
    public string Title(Account account) => HidesNames && !account.IsDefault ? Name(account) : $"{Providers.Label(account.Provider)} ({Name(account)})";

    /// A message from elsewhere can name an account, a folder or a person. Better a sentence that says less.
    public string Safe(string text)
    {
        if (HidesNames && (text.StartsWith('\'') || text.AsSpan().ContainsAny("\\/@\"") || text.Contains('“') || text.Contains(" '") || all.SelectMany(a => a.Account.Tags.Append(a.Account.Name)).Any(n => n != Account.DefaultName && text.Contains(n, StringComparison.OrdinalIgnoreCase))))
            return "What was said here can have a name in it, so it is hidden. Press H to show names, and look or try again.";
        return Straight(HidesEmails ? Email().Replace(text, "hidden email") : text);
    }
    /// An older console has no curly quotes or long dashes.
    private static string Straight(string text) => text.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace('–', '-').Replace('—', '-').Replace("…", "...");
    [GeneratedRegex(@"[^\s@<>()]+@[^\s@<>()]+")] private static partial Regex Email();

    // Keys

    /// The letter as it is printed on the key, also while another alphabet is chosen.
    private static char Letter(ConsoleKeyInfo key)
    {
        // Both together are the AltGr key, which some keyboards need for a bracket.
        if ((key.Modifiers & (ConsoleModifiers.Control | ConsoleModifiers.Alt)) is ConsoleModifiers.Control or ConsoleModifiers.Alt) return '\0';
        return char.IsAscii(key.KeyChar) ? char.ToLowerInvariant(key.KeyChar) : key.Key is >= ConsoleKey.A and <= ConsoleKey.Z ? (char)('a' + (key.Key - ConsoleKey.A)) : '\0';
    }

    public ScreenWork? Press(ConsoleKeyInfo key)
    {
        var letter = Letter(key);
        // Nothing is done that can't be seen. A question or a text waits until there is room again.
        if (isTooSmall) return letter == 'q' || key.Key == ConsoleKey.Escape ? new(Do.Quit) : null;
        if (question is { } asked)
        {
            if (letter == 'y') { question = null; return asked.Work with { IsSure = true }; }
            if (letter == 'n' || key.Key == ConsoleKey.Escape) { question = null; Say("Nothing was changed."); }
            return null;
        }
        if (typing is not null) return Type(key);
        // It was read by now, and belongs to what was done before.
        if (Busy is null) Say("");
        switch (key.Key)
        {
            case ConsoleKey.Escape when page != Page.Accounts: page = Page.Accounts; return null;
            case ConsoleKey.Escape: return new(Do.Quit);
            case ConsoleKey.Tab: page = (Page)(((int)page + (key.Modifiers.HasFlag(ConsoleModifiers.Shift) ? 2 : 1)) % 3); return null;
            case ConsoleKey.F1: page = Page.Help; return null;
            case ConsoleKey.UpArrow: Move(-1); return null;
            case ConsoleKey.DownArrow: Move(1); return null;
            case ConsoleKey.PageUp: Move(-10); return null;
            case ConsoleKey.PageDown: Move(10); return null;
            case ConsoleKey.Home: Move(-1000); return null;
            case ConsoleKey.End: Move(1000); return null;
            case ConsoleKey.LeftArrow when page == Page.Settings: return Step(-1);
            case ConsoleKey.RightArrow when page == Page.Settings: return Step(1);
        }
        switch (letter)
        {
            case 'q': return new(Do.Quit);
            case '1': page = Page.Accounts; return null;
            case '2' or 's': page = Page.Settings; return null;
            case '3' or '?': page = Page.Help; return null;
            case 'h':
                if (!isKnown) return Refuse("The settings can't be read now, so names stay hidden.");
                if (!HidesNames)
                {
                    // At once, whoever looks on, and also when it can't be saved.
                    hidesNow = true;
                    Cover();
                    return Idle(new(Do.Set, Text: "hide-names", Value: "on"));
                }
                if (Busy is null) hidesNow = false;
                return Busy is null && !Is("hide-names") ? null : Idle(new(Do.Set, Text: "hide-names", Value: "off"));
            case 'u': return Idle(new(Do.LookForUpdate));
            case 'r': return all.Count > 0 && !all.Any(a => AppParts.HasLimits(a.Account.Provider)) ? Refuse("No account here has limits that OmniGraft can read yet.") : new(Do.Refresh);
        }
        if (page != Page.Accounts) return null;
        if (key.Key == ConsoleKey.Enter || letter == ' ') { showsDetails = !showsDetails; return null; }
        if (letter == 'a')
            return Write("New account, as app and name, such as: claude work", "", t => new(Do.Add, Text: t));
        if (Its?.Account is not { } account) return null;
        if (!AppParts.HasDesktop(account.Provider) && InTerminal(letter, account.Provider) is { } instead) return Refuse(instead);
        switch (letter)
        {
            case 'o': return ForOwn(account, new(Do.Open, account));
            case 'c':
                if (ForOwn(account, new(Do.Close, account)) is { } close) Ask($"Close {Title(account)}? Work that it is in the middle of stops.", close);
                return null;
            case 'w': return account.IsDefault ? Refuse("The default account uses your usual browser.") : ForOwn(account, new(Do.Web, account));
            case 'n': return account.IsDefault ? Refuse("The default account keeps its name.") : Write($"New name for {account.Name}", account.Name, t => t == account.Name ? null : new(Do.Rename, account, t));
            case 't': return Write("Tags, with commas between them", string.Join(", ", account.Tags), t => new(Do.Tags, account, t));
            case 'e': return Write("Note", account.Note ?? "", t => new(Do.Note, account, t));
            case '[': return account.IsDefault ? Refuse("The default account stays first.") : Idle(new(Do.MoveUp, account));
            case ']': return account.IsDefault ? Refuse("The default account stays first.") : Idle(new(Do.MoveDown, account));
        }
        return null;
    }

    /// What to say about a key for the window of an app that OmniGraft knows only as a command. This terminal is taken by the view itself.
    private static string? InTerminal(char letter, Provider app) => letter switch
    {
        'o' => $"{Providers.Label(app)} has no app that OmniGraft can open. In a terminal: omnigraft run {Providers.Key(app)} <name>. To sign in: omnigraft login {Providers.Key(app)} <name>.",
        'c' => $"Accounts of {Providers.Label(app)} run in a terminal. Close them there.",
        'w' => $"OmniGraft can't open a web page as an account of {Providers.Label(app)} yet.",
        _ => null,
    };

    private ScreenWork? Refuse(string why) { Say(why, true); return null; }
    private ScreenWork? Idle(ScreenWork work) => Busy is null ? work : Refuse("Something else isn't done yet. Try again in a moment.");
    private ScreenWork? ForOwn(Account account, ScreenWork work) => account.LimitsOnly ? Refuse("Only the limits of this account are shown. Its folder belongs to another tool.") : Idle(work);

    private ScreenWork? Write(string label, string text, Func<string, ScreenWork?> use)
    {
        if (HidesNames) return Refuse("Names are hidden, and this would show one. Press H to show them first.");
        if (Busy is not null) return Idle(new(Do.Quit));
        Say("");
        typing = new(label, AccountFile.Plain(text), use);
        return null;
    }

    private ScreenWork? Type(ConsoleKeyInfo key)
    {
        var (label, text, use) = typing!;
        switch (key.Key)
        {
            case ConsoleKey.Escape: typing = null; Say("Nothing was changed."); return null;
            case ConsoleKey.Enter: typing = null; return use(text.Trim());
            case ConsoleKey.Backspace:
                if (text.Length > 0) typing = new(label, text[..^(text.Length > 1 && char.IsLowSurrogate(text[^1]) ? 2 : 1)], use);
                return null;
        }
        if (key.KeyChar >= ' ' && key.KeyChar != '\x7f' && text.Length < 1000) typing = new(label, text + key.KeyChar, use);
        return null;
    }

    private void Move(int by)
    {
        if (page == Page.Accounts) at = Math.Clamp(at + by, 0, Math.Max(0, all.Count - 1));
        else if (page == Page.Settings) setting = Math.Clamp(setting + by, 0, SettingTable.All.Count - 1);
        else helpFrom = Math.Clamp(helpFrom + by, 0, Help.Length - 1);
    }

    /// To the value before or behind, as with the arrows in a box of the window.
    private ScreenWork? Step(int by)
    {
        if (!isKnown) return Refuse("The settings can't be read now, so nothing is changed.");
        var (its, now) = (Chosen, Chosen.In(own));
        var next = its.Values.ToList().IndexOf(now) + by;
        if (next < 0 || next >= its.Values.Count) return null;
        var value = its.Values[next];
        if (its.Refusal(own, value) is { } why) return Refuse(why);
        var work = new ScreenWork(Do.Set, Text: its.Name, Value: value.Word);
        if (Busy is null && its.WarningFor(value) is { } warning) { Ask(warning + " Go on?", work); return null; }
        return Idle(work);
    }

    // Lines

    /// At most this many, and each at least one cell shorter than the window, as some terminals go on in the next line after the last cell.
    public IReadOnlyList<ScreenLine> Render(int width, int height, DateTimeOffset now)
    {
        var most = Math.Max(1, width - 1);
        isTooSmall = width < LeastWidth || height < LeastHeight;
        if (isTooSmall)
            return [.. Cells.Wrap($"Make the window larger: at least {LeastWidth} by {LeastHeight}. It is {width} by {height}. Q ends.", most).Take(Math.Max(1, height)).Select(l => new ScreenLine(l))];
        var head = string.Concat(IsNarrow(most) ? "" : "OmniGraft   ", string.Join("  ", Enum.GetValues<Page>().Select(p => p == page ? $"[{(int)p + 1} {p}]" : $" {(int)p + 1} {p} ")), HidesNames ? "   names are hidden" : HidesEmails ? "   emails are hidden" : "");
        var foot = Foot(most, height);
        var room = height - 2 - foot.Count;
        var body = page switch { Page.Accounts => Accounts(most, room, now), Page.Settings => Settings(most, room), _ => [.. Help.Skip(Math.Min(helpFrom, Math.Max(0, Help.Length - room))).Take(room).Select(l => new ScreenLine(l))] };
        while (body.Count < room) body.Add(new(""));
        return [.. new[] { new ScreenLine(head, Shade.Title), new("") }.Concat(body).Concat(foot).Select(l => l with { Text = Cells.Cut(l.Text, most) })];
    }

    private List<ScreenLine> Foot(int most, int height)
    {
        List<ScreenLine> said = question is { } asked ? [.. Short(asked.Text), new("Y yes   N no", Shade.Title)]
            : typing is { } its ? [new(its.Label + ":"), new("> " + Cells.End(its.Text, most - 3) + "_", Shade.Title), new("Enter saves it   Esc leaves it as it is", Shade.Quiet)]
            : message.Length > 0 ? Short((isProblem ? "! " : "") + Safe(message)) : [new("")];
        if (question is null && typing is null)
            said.AddRange(page switch
            {
                // A low window has no room for all of them.
                Page.Accounts when height < 20 => [new("Up/Down choose  Enter details  O open  ? all keys  Q quit", Shade.Quiet)],
                Page.Accounts => [new("Up/Down choose  Enter details  O open  C close  W web  R refresh  A add  N name", Shade.Quiet), new("T tags  E note  [ ] move  H hide names  S settings  U update  ? help  Q quit", Shade.Quiet)],
                Page.Settings => [new("Up/Down choose  Left/Right change  H hide names  U update  Esc back  Q quit", Shade.Quiet)],
                _ => [new("Up/Down scroll  Esc back  Q quit", Shade.Quiet)],
            });
        // Where it is narrow, the keys go on in another line.
        return [.. said.SelectMany(l => Cells.Width(l.Text) > most && l.Shade == Shade.Quiet ? Keys(l.Text, most).Select(t => l with { Text = t }) : [l])];

        List<ScreenLine> Short(string text) { var lines = Cells.Wrap(text, most); return [.. (lines.Count <= 4 ? lines : [.. lines.Take(3), lines[3] + " ..."]).Select(l => new ScreenLine(l))]; }
    }

    private static IEnumerable<string> Keys(string text, int most)
    {
        var line = "";
        foreach (var part in text.Split("  "))
        {
            if (line.Length > 0 && line.Length + 2 + part.Length > most) { yield return line; line = ""; }
            line = line.Length == 0 ? part : $"{line}  {part}";
        }
        yield return line;
    }

    /// Those around the chosen one that fit.
    private static List<ScreenLine> Around(List<ScreenLine> lines, int chosen, int room)
    {
        if (lines.Count <= room) return lines;
        // With the heading above it.
        var from = Math.Clamp(chosen - room / 2, 0, lines.Count - room);
        return lines.GetRange(from, room);
    }

    private List<ScreenLine> Accounts(int most, int room, DateTimeOffset now)
    {
        if (all.Count == 0) return [new(wasListed ? "There is no account yet." : "")];
        var details = showsDetails ? Details(most, now) : [];
        var name = Math.Clamp(most - (IsNarrow(most) ? 51 : 62), 8, 40);
        var (lines, chosen) = (new List<ScreenLine>(), 0);
        for (var i = 0; i < all.Count; i++)
        {
            if (i == 0 || all[i].Account.Provider != all[i - 1].Account.Provider) lines.Add(new(Providers.Label(all[i].Account.Provider), Shade.Title));
            if (i == at) chosen = lines.Count;
            lines.Add(Row(all[i], i == at, name, IsNarrow(most), now));
        }
        var head = $"  {"ACCOUNT".PadRight(name)}  OPEN    {"LOWEST LIMIT",-14}  LEFT  {(IsNarrow(most) ? "" : new string(' ', 11))}  RESETS";
        // The list comes first, with a few lines at least where it has them.
        var forList = Math.Max(Math.Min(6, room), room - details.Count - 1);
        List<ScreenLine> body = [new(head, Shade.Quiet), .. Around(lines, chosen, forList - 1)];
        var left = Math.Max(0, room - body.Count - 1);
        if (details.Count > left) details = left < 2 ? [] : [.. details.Take(left - 1), new("  ... make the window higher for the rest")];
        return details.Count > 0 ? [.. body, new(""), .. details] : body;
    }

    private ScreenLine Row(ScreenAccount its, bool isChosen, int width, bool isNarrow, DateTimeOffset now)
    {
        var limit = its.Reading?.Limits.Where(l => !l.Extra).DefaultIfEmpty(its.Reading.Limits.FirstOrDefault()).MinBy(l => l?.Remaining);
        var state = its.Account.LimitsOnly || !AppParts.HasDesktop(its.Account.Provider) ? "-" : its.IsOpen switch { true => "open", false => "-", null => "?" };
        var start = $"{(isChosen ? ">" : " ")} {Cells.Pad(Name(its.Account), width)}  {state,-6}  ";
        if (limit is null) return new(start + Why(its), isChosen ? Shade.Chosen : Shade.Quiet);
        var shade = isChosen ? Shade.Chosen : ShadeOf(limit);
        return new($"{start}{Cells.Pad(limit.Name, 14)}  {Figure(limit, isNarrow)}  {(limit.Resets is { } resets ? LimitText.When(resets, now) : "-")}{Signs(its, now)}", shade);
    }

    private static string Signs(ScreenAccount its, DateTimeOffset now) => (Caveat(its, now) is null ? "" : "*") + (its.SharesWith.Count == 0 ? "" : "=") is { Length: > 0 } signs ? " " + signs : "";

    /// What changes how the figures must be read. It has a star in the list too.
    private static string? Caveat(ScreenAccount its, DateTimeOffset now) => its.Reading is not { } reading ? null
        : LimitSource.ToName(reading.Source, its.Account.ReadFrom) is { } other ? $"It was read with the sign-in of {other}, which can be another person's."
        : now - reading.Read > TimeSpan.FromMinutes(10) ? "This is no longer new." : null;

    private static string Why(ScreenAccount its) => !AppParts.HasLimits(its.Account.Provider) ? "can't be read yet" : its.Reading?.Stopped is not null ? "stopped, see its details" : its.Account.Paused ? "checks are off" : its.Problem is not null ? "not known, see its details" : its.WasAsked ? "no limits are known" : "reading...";
    private Shade ShadeOf(Limit limit) => Math.Floor(limit.Remaining) < Level("red-below") ? Shade.Low : Math.Floor(limit.Remaining) < Level("amber-below") ? Shade.Soon : Shade.None;

    private static bool IsNarrow(int most) => most < 76;

    /// The percentage, a sign for one that is low, and the same as a bar where there is room.
    private string Figure(Limit limit, bool isNarrow)
    {
        var full = (int)Math.Clamp(Math.Floor(limit.Remaining / 10 + 0.0001), 0, 10);
        return $"{LimitText.Left(limit),4}{ShadeOf(limit) switch { Shade.Low => "!!", Shade.Soon => "! ", _ => "  " }}{(isNarrow ? "" : $" {new string('#', full)}{new string('.', 10 - full)}")}";
    }

    private List<ScreenLine> Details(int most, DateTimeOffset now)
    {
        if (Its is not { } its) return [];
        List<ScreenLine> lines = [new($"--- {Title(its.Account)} ", Shade.Title)];
        lines[0] = lines[0] with { Text = lines[0].Text.PadRight(most, '-') };
        if (its.Reading is { } reading)
        {
            if (reading.Stopped is { } stopped) Add(Safe(stopped));
            // What changes how the figures must be read comes before them, as the end can be cut off.
            if (its.Problem is { } why) Add(Safe(why));
            if (Caveat(its, now) is not null) Read(reading);
            foreach (var limit in reading.Limits)
                lines.Add(new($"  {Cells.Pad(limit.Name, IsNarrow(most) ? 14 : 22)}  {Figure(limit, IsNarrow(most))}  {Cells.Pad(limit.Resets is { } resets ? $"resets {LimitText.When(resets, now)}" : "", 19)}  {LimitText.Pace(limit, reading.Read, now)}".TrimEnd(), ShadeOf(limit)));
            if (Caveat(its, now) is null) Read(reading);
            if (its.SharesWith.Count > 0) Add($"= Uses the same limits as {string.Join(" and ", its.SharesWith.Select(Name))}. They count once.");
        }
        else if (its.Problem is { } problem) Add(Safe(problem));
        else if (!AppParts.HasLimits(its.Account.Provider)) Add(Usage.NotYet(its.Account.Provider));
        else Add(its.Account.Paused ? "Its limits aren't read, as you chose in the window." : its.WasAsked ? "No limits are known now." : "Its limits are being read.");
        if (its.Email is { } email) Add("Signed in as " + (HidesEmails ? "hidden email" : email));
        if (!HidesNames && its.Account.Tags.Count > 0) Add("Tags: " + string.Join(", ", its.Account.Tags));
        if (!HidesNames && its.Account.Note is { Length: > 0 } note) Add("Note: " + note);
        return lines;

        void Read(LastReading reading) => Add($"{(Caveat(its, now) is null ? "" : "* ")}Read at {LimitText.When(reading.Read, now)}. {Caveat(its, now)}{(reading.Plan is { } plan ? $" Plan: {plan}." : "")}");
        void Add(string text) => lines.AddRange(Cells.Wrap(text, most - 2).Select(l => new ScreenLine("  " + l)));
    }

    private List<ScreenLine> Settings(int most, int room)
    {
        if (!isKnown) return [.. Cells.Wrap("The settings can't be read now: the file is damaged, or another program holds it. Names are hidden and nothing is changed until it can be read.", most).Select(l => new ScreenLine(l))];
        var (its, value) = (Chosen, Chosen.In(own));
        List<ScreenLine> about = [new((its.Group.Length + its.Title.Length + 7 > most ? $"--- {its.Title} " : $"--- {its.Group}: {its.Title} ").PadRight(most, '-'), Shade.Title)];
        void Add(string text) => about.AddRange(Cells.Wrap(text, most - 2).Select(l => new ScreenLine("  " + l)));
        Add(its.Values.Count > 12 ? $"Now {value.Word}. Left and Right go to the one before and after." : string.Join(", ", its.Values.Select(v => v == value ? $"[{v.Word}]" : v.Word)));
        if (value.About.Length > 0) Add($"{value.Word}: {value.About}");
        if (its.Needs?.Invoke(own) is { } why) Add(why);
        Add($"In a terminal: omnigraft settings {its.Name} <value>");
        var (lines, chosen) = (new List<ScreenLine>(), 0);
        var title = SettingTable.All.Max(s => s.Title.Length);
        var group = "";
        foreach (var s in SettingTable.All)
        {
            if (s.Group != group) lines.Add(new(group = s.Group, Shade.Title));
            var isChosen = s == its;
            if (isChosen) chosen = lines.Count;
            var isOff = s.Needs?.Invoke(own) is not null;
            lines.Add(new($"{(isChosen ? ">" : " ")} {s.Title.PadRight(Math.Min(title, most - 28))}  {s.In(own).Word}{(isOff ? " (off now)" : "")}", isChosen ? Shade.Chosen : isOff ? Shade.Quiet : Shade.None));
        }
        var body = Around(lines, chosen, room - about.Count - 1);
        while (body.Count < room - about.Count - 1) body.Add(new(""));
        return [.. body, new(""), .. about];
    }

    private static readonly string[] Help =
    [
        "Accounts",
        "  Up, Down             Choose an account        Enter    Its details, or not",
        "  O                    Open its app             C        Close its app",
        "  W                    Open its web page        R        Read all limits again",
        "  A                    Add an account           N        Give it another name",
        "  T, E                 Change its tags, note    [ and ]  Move it up or down",
        "  Kimi and Grok have only a command: O, C and W don't work for them.",
        "",
        "  A limit is read at most once a minute. ! means it runs low, !! very low.",
        "  * stands behind figures that are old or were read with another sign-in,",
        "  = behind limits that several accounts here share.",
        "",
        "Everywhere",
        "  Tab, 1, 2, 3         Go to another page       H        Hide or show names",
        "  U                    Look for an update       Q        End this view",
        "",
        "Better done with a command of its own, as it needs the terminal or more words:",
        "  omnigraft run, login, resume      Work in this terminal as an account",
        "  omnigraft remove, import, export  Take accounts away, or bring them along",
        "  omnigraft agents, tokens, doctor  Sessions, use and cost, and problems",
        "  omnigraft help                    All of them",
        "",
        "With a screen reader, the commands say the same line by line:",
        "  omnigraft list, omnigraft usage, omnigraft settings",
    ];
}
