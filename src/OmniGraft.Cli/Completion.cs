using System.Runtime.InteropServices;
using System.Text;
using OmniGraft.Core;

/// <summary>What Tab offers behind omnigraft. The commands, options and places for names are read from the help, so that none can be forgotten here.</summary>
internal static class Completion
{
    public const string Usage = "omnigraft completion powershell|bash";

    public static string Where(string shell) => shell == TabCompletion.PowerShell ? $"""

        Put this line at the end of your profile, the file PowerShell reads when it starts:
          1. Type: {TabCompletion.OpenProfile}
          2. If Notepad asks whether to make the file, choose Yes. Paste the line at the end, save, and open a new terminal.
        Windows PowerShell 5.1 and PowerShell 7 each have a profile of their own.

        PowerShell 7 needs nothing else. Windows PowerShell 5.1 reads a profile only when scripts are allowed. Until then it shows an error in
        each new window once there is a profile. Whether to allow them is your choice, and OmniGraft never changes it:
          {TabCompletion.AllowScripts}
        lets you, and nobody else on this PC, run scripts made on it, and downloaded ones only when they are signed. To undo that:
          {TabCompletion.UndoAllowScripts}

        To try the line in this window only: omnigraft completion powershell | Invoke-Expression
        To undo it, delete the line. It starts nothing until you press Tab behind omnigraft. The first Tab in each window then loads what
        completes the words from the omnigraft command of this PC, so an update of OmniGraft also updates that.
        """ : """

        Put this line at the end of the file .bashrc in your home folder, and open a new Git Bash. This opens it: notepad ~/.bashrc
        If Tab then does nothing: with a file .bash_profile, .bash_login or .profile there, Git Bash reads only the first of these. It has to
        contain the line: test -f ~/.bashrc && . ~/.bashrc
        To try it in this window only: eval "$(omnigraft completion bash)"
        To undo it, delete the line. It starts nothing until you press Tab behind omnigraft. The first Tab in each window then loads what
        completes the words from the omnigraft command of this PC, so an update of OmniGraft also updates that.
        """;

    /// Whether a person sees the output. A window of Git Bash gives a pipe to a Windows program, so it looks like a file.
    public static bool IsSeen()
    {
        if (!Console.IsOutputRedirected) return true;
        var name = new byte[1028];
        return GetFileInformationByHandleEx(GetStdHandle(-11), 2, name, name.Length) && BitConverter.ToInt32(name) is > 0 and <= 1024 and var length && IsBashWindow(Encoding.Unicode.GetString(name, 4, length));
    }

    /// Such as \msys-dd50a72ab4668b33-pty0-to-master. Between two programs it is another kind of pipe.
    internal static bool IsBashWindow(string pipe) => (pipe.StartsWith(@"\msys-", StringComparison.Ordinal) || pipe.StartsWith(@"\cygwin-", StringComparison.Ordinal))
        && pipe.Contains("-pty", StringComparison.Ordinal) && pipe.Contains("-to-master", StringComparison.Ordinal);

    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern bool GetFileInformationByHandleEx(nint file, int kind, byte[] answer, int size);

    /// Kind is what stands between < and >, "" for a word that is typed as it is.
    internal sealed record Slot(string Text, string Kind, bool IsOptional);
    /// Kind is what its value is, or null without one.
    internal sealed record Option(string Name, string? Kind, string About) { public bool IsRepeated => About.Contains("more than once"); }
    /// Needed are options without which it is another command, with how many places stand before each. IsOpen when everything after its places belongs to another program.
    internal sealed record Form(string Command, IReadOnlyList<Slot> Slots, List<Option> Options, IReadOnlyList<(string Name, int Before)> Needed, bool IsOpen, string About);
    internal sealed record Offer(string Text, string About);
    /// IsFile when the shell should offer its files.
    internal sealed record Offers(IReadOnlyList<Offer> All, bool IsFile = false);

    /// The commands with what can follow them, from a help text. A line begins with two spaces for a command and with six for an option of it.
    /// Without regular expressions, as those take longer to get ready than all the rest, and somebody waits.
    internal static IReadOnlyList<Form> Forms(string help)
    {
        var (forms, isInside) = (new List<Form>(), false);
        foreach (var raw in help.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("<app>", StringComparison.Ordinal)) break;
            isInside |= line.StartsWith("Usage:", StringComparison.Ordinal);
            var text = line.TrimStart(' ');
            var depth = line.Length - text.Length;
            if (!isInside || depth is not (2 or 6)) continue;
            // The explanation stands apart by at least two spaces.
            var end = text.IndexOf("  ", StringComparison.Ordinal);
            var (typed, about) = end < 0 ? (text, "") : (text[..end], text[end..].TrimStart());
            if (depth == 2) forms.Add(FormOf(typed.Split(' '), about));
            else AddOptions(forms[^1].Options, typed.Split(' '), about);
        }
        return forms;
    }

    /// Such as --from <date>, --to <date>
    private static void AddOptions(List<Option> options, string[] parts, string about)
    {
        for (var i = 0; i < parts.Length; i++)
            if (parts[i].StartsWith('-'))
                options.Add(new(parts[i].TrimEnd(','), !parts[i].EndsWith(',') && i + 1 < parts.Length && parts[i + 1].StartsWith('<') ? parts[i + 1].Trim('<', '>', ',') : null, about));
    }

    /// Such as [<app> [<name>]] [--json]
    private static Form FormOf(string[] parts, string about)
    {
        var (slots, options, needed, isOpen, depth) = (new List<Slot>(), new List<Option>(), new List<(string, int)>(), false, 0);
        foreach (var part in parts.Skip(1))
        {
            foreach (var c in part) if (c == '[') depth++;
            foreach (var one in part.Trim('[', ']').Split('|'))
                if (one is "--" or "args...") isOpen = true;
                else if (one.StartsWith('-'))
                {
                    options.Add(new(one, null, about));
                    if (depth == 0) needed.Add((one, slots.Count));
                }
                else slots.Add(one.StartsWith('<') ? new(one, one.Trim('<', '>'), depth > 0) : new(one, "", depth > 0));
            foreach (var c in part) if (c == ']') depth--;
        }
        return new(parts[0], slots, options, needed, isOpen, about);
    }

    /// What fits after these words, for a word that begins with last.
    internal static Offers After(IReadOnlyList<Form> forms, IReadOnlyList<string> typed, string last, Func<bool, IReadOnlyList<TabCompletion.Known>> accounts, Func<IReadOnlyList<string>>? services = null)
    {
        List<Offer> Fitting(IEnumerable<Offer> all) => [.. all.Where(o => o.Text.StartsWith(last, StringComparison.OrdinalIgnoreCase)).DistinctBy(o => o.Text)];
        if (typed.Count == 0) return new(Fitting(forms.Where(f => last.Length > 0 || !f.Command.StartsWith('-')).Select(f => new Offer(f.Command, f.About))));

        var command = typed[0].ToLowerInvariant();
        forms = [.. forms.Where(f => f.Command == command)];
        var valued = forms.SelectMany(f => f.Options).Where(o => o.Kind is not null).DistinctBy(o => o.Name).ToDictionary(o => o.Name, o => o.Kind!);
        var (words, chosen) = (new List<string>(), new List<string>());
        string? open = null;
        foreach (var word in typed.Skip(1))
            if (open is not null) open = null;
            else if (!word.StartsWith('-')) words.Add(word);
            else if (forms.Any(f => f.IsOpen)) return new([], IsFile: true);
            else
            {
                chosen.Add(word.ToLowerInvariant());
                open = valued.GetValueOrDefault(chosen[^1]);
            }
        if (open is not null) return Of(open, isValue: true);

        forms = [.. forms.Where(f => chosen.All(c => f.Options.Any(o => o.Name == c)) && (f.IsOpen || words.Count <= f.Slots.Count) && f.Slots.Zip(words).All(p => Takes(p.First, p.Second))
            // Else the name in "project <app> <name>" would count as the folder in "project <app> --remove <folder>".
            && f.Needed.All(n => chosen.Contains(n.Name) || words.Count <= n.Before))];
        // A word of the command itself, such as claude-graft, isn't the name of a file as well.
        for (var i = 0; i < words.Count; i++)
            if (forms.Where(f => i < f.Slots.Count && f.Slots[i].Kind.Length == 0).ToList() is { Count: > 0 } exact) forms = exact;
        var ends = forms.Where(f => words.Count >= f.Slots.Count || f.Slots[words.Count].IsOptional).ToList();
        var options = Fitting((last.Length > 0 ? forms : ends).SelectMany(f => f.Options).Where(o => (o.IsRepeated || !chosen.Contains(o.Name)) && !IsRefused(o.Name)).Select(o => new Offer(o.Name, o.About)));
        if (last.StartsWith('-')) return new(options, IsFile: options.Count == 0 && forms.Any(f => f.IsOpen));
        // A place behind an option counts once that option is there.
        var places = forms.Where(f => words.Count < f.Slots.Count && f.Needed.All(n => chosen.Contains(n.Name)) && !(command == "tags" && chosen.Contains("--clear"))).Select(f => f.Slots[words.Count])
            .Select(s => s.Kind.Length == 0 ? new(Fitting([new(s.Text, forms.First(f => f.Slots.Contains(s)).About)])) : Of(s.Kind, isValue: false)).ToList();
        return new([.. places.SelectMany(p => p.All).Concat(options).DistinctBy(o => o.Text)], places.Any(p => p.IsFile) || forms.Any(f => f.IsOpen && words.Count >= f.Slots.Count));

        Offers Of(string kind, bool isValue)
        {
            switch (kind)
            {
                case "file" or "folder": return new([], IsFile: true);
                case "app":
                    var apps = Fitting(TabCompletion.Apps.Where(p => Works(command, p)).Select(p => new Offer(Providers.Key(p), Providers.Label(p))));
                    // The other words for them are only for who begins to type one.
                    return new(apps.Count > 0 ? apps : Fitting([new("codex", "ChatGPT"), new("agy", "Antigravity")]));
                case "name" or "old" or "other" when command != "add" && App() is { } app && Works(command, app):
                    return new(Fitting(accounts(false).Where(a => a.App == app && (isValue ? !a.Name.Equals(words.ElementAtOrDefault(1), StringComparison.OrdinalIgnoreCase) && !(command == "resume" && a.IsOnlyRead) : Has(command, a))).Select(a => new Offer(a.Name, $"{Providers.Label(a.App)} account"))));
                case "tags" when App() is { } its:
                    var all = accounts(true);
                    return new(Fitting((chosen.Contains("--remove") ? all.Where(a => a.App == its && a.Name.Equals(words[1], StringComparison.OrdinalIgnoreCase)) : all)
                        .SelectMany(a => a.Tags).Order(StringComparer.CurrentCultureIgnoreCase).Select(t => new Offer(t, "Tag"))));
                case "service": return new(Fitting((services?.Invoke() ?? []).Select(s => new Offer(s, "API service"))));
                case "setting": return new(Fitting(SettingTable.All.Select(s => new Offer(s.Name, $"{s.Group}: {s.Title}"))));
                case "value" when words.Count > 0 && SettingTable.Find(words[0]) is { } setting: return new(Fitting(setting.Values.Select(v => new Offer(v.Word, v.About))));
                case "region": return new(Fitting(KimiGrok.Sites.Select(s => new Offer(s.Region, s.Site))));
                default: return new([]);
            }
        }
        // What the command itself would refuse with what is there already.
        bool IsRefused(string option) => App() is { } whose && !Works(command, whose) || Apart.Any(a => a.Command == command && (a.One.Contains(option) && a.Other.Any(chosen.Contains) || a.Other.Contains(option) && a.One.Any(chosen.Contains))) || (command, option) switch
        {
            ("tags" or "note", "--clear") => words.Count > 2,
            ("resume", "--copy") => App() is { } its && !ChatResume.CanCopy(its),
            ("add", "--folder") => App() is { } added && !AppParts.CanUseFolder(added),
            ("login", "--region") => App() != Provider.Kimi,
            // Its value stands right behind the ID.
            ("resume", "--as") => words.Count < 3 || App() is not { } holder || !AppParts.CanResumeAsAnother(holder),
            ("remove", "--delete-data" or "--for-good") => words.Count == 2 && accounts(false).Any(a => a.App == App() && a.KeepsFolder && a.Name.Equals(words[1], StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };
        Provider? App() => forms.SelectMany(f => f.Slots.Zip(words)).FirstOrDefault(p => p.First.Kind == "app").Second is { } word ? AppOf(word) : null;
    }

    /// Options that a command doesn't take together: none of One with any of Other.
    private static readonly (string Command, string[] One, string[] Other)[] Apart =
    [
        ("tags", ["--add", "--remove", "--clear"], ["--add", "--remove", "--clear"]),
        ("move", ["--before", "--after", "--first", "--last"], ["--before", "--after", "--first", "--last"]),
        ("resume", ["--copy"], ["--as"]),
        ("alias", ["--yes"], ["--remove"]),
        ("usage", ["--json"], ["--watch", "--every"]),
        ("pc", ["--json"], ["--others"]),
        ("tokens", ["--today", "--week", "--month"], ["--today", "--week", "--month", "--from", "--to"]),
        ("tokens", ["--by-model", "--by-project", "--by-day"], ["--by-model", "--by-project", "--by-day", "--csv", "--out"]),
        ("tokens", ["--json"], ["--csv", "--out"]),
    ];

    private static Provider? AppOf(string word)
    {
        try { return Providers.Parse(word); }
        catch (GraftException) { return null; }
    }

    private static bool Takes(Slot slot, string word) => slot.Kind switch
    {
        "" => slot.Text.Equals(word, StringComparison.OrdinalIgnoreCase), "app" => AppOf(word) is not null, "word" => word.Contains('-'), _ => true,
    };

    /// Whether OmniGraft can do with this app what the command is for. Else it would only say that it can't.
    private static bool Works(string command, Provider app) => command switch
    {
        "close" => AppParts.HasDesktop(app), "web" => AppParts.HasPage(app), "usage" or "limits" or "check" => AppParts.HasLimits(app),
        "tokens" => AppParts.HasTokens(app), "resume" or "chat" or "secrets" => AppParts.HasConversations(app), "share" or "unshare" => AppParts.CanCopyChats(app), "linux" => AppParts.HomeVariable(app) is not null, "service" or "with" => app != Provider.Antigravity, _ => true,
    };

    /// Whether a command does something with this account. The others would only be refused.
    private static bool Has(string command, TabCompletion.Known account) => account.Name == Account.DefaultName ? command is not ("rename" or "remove" or "login" or "move" or "export" or "web")
        : !account.IsOnlyRead || command is "usage" or "limits" or "resets" or "check" or "tokens" or "secrets" or "tags" or "note" or "move" or "rename" or "remove";

    /// Never a word about what went wrong, as it would land in the middle of what somebody types, and never long.
    public static void Answer(string[] args, string root, Stream output)
    {
        var work = Task.Run(() =>
        {
            try { return Write(args, root); }
            catch (Exception) { return ""; }
        });
        if (!work.Wait(TimeSpan.FromSeconds(1)) || work.Result.Length == 0) return;
        try
        {
            output.Write(Encoding.UTF8.GetBytes(work.Result));
            output.Flush();
        }
        catch (IOException) { }
    }

    /// For PowerShell in Base64: its version, where the cursor is, the word there as PowerShell reads it, and the whole command. For bash its version, what stands before the cursor
    /// and behind it, and the end of the first that will be replaced. More than that comes from a later function, and doesn't matter. See TabCompletion.Loaded for the answer.
    internal static string Write(string[] args, string root)
    {
        if (args is [TabCompletion.PowerShell or TabCompletion.Bash, TabCompletion.Load, TabCompletion.Version, ..]) return TabCompletion.Loaded(args[0]);
        var (isBash, line, at) = (false, "", 0);
        if (args is [TabCompletion.PowerShell, TabCompletion.Version, var asked, ..])
        {
            if (Encoding.UTF8.GetString(Convert.FromBase64String(asked)).Split('\0') is not [_, var cursor, _, var whole, ..] || !int.TryParse(cursor, out at) || at is < 0 or > 1 << 16) return "";
            line = whole;
        }
        else if (args is [TabCompletion.Bash, TabCompletion.Version, _, var before, var behind, _, ..]) (isBash, line, at) = (true, before + behind, before.Length);
        else return "";
        var typed = TabCompletion.Read(line, at, isBash);
        // PowerShell does that by itself.
        if (isBash && typed.IsTarget) return "+default\n";
        if (!typed.IsCertain || typed.Words.Count == 0) return "";
        var offers = After(Forms(Help.Text), [.. typed.Words.Skip(1)], typed.Last, withTags => TabCompletion.Accounts(root, withTags), () => [.. new ApiServices(root).Load().Services.Select(s => s.Name)]);
        // The shell offers files only where nothing else fits.
        if (offers is { IsFile: true, All.Count: > 0 }) offers = new([.. offers.All, .. FilesHere(typed.Last, isBash)]);
        return isBash ? ForBash(offers, typed, args[5]) : ForPowerShell(offers, typed);
    }

    private static IEnumerable<Offer> FilesHere(string last, bool isBash)
    {
        // With many, a list helps nobody.
        try
        {
            return [.. new DirectoryInfo(Environment.CurrentDirectory).EnumerateFileSystemInfos().Where(f => f.Name.StartsWith(last, StringComparison.OrdinalIgnoreCase) && TabCompletion.IsFit(f.Name) && f.Name[0] != '.' && !f.Attributes.HasFlag(FileAttributes.Hidden))
                .Take(200).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Select(f => (f.Name, IsFolder: f is DirectoryInfo)).Select(f => new Offer(isBash ? f.Name + (f.IsFolder ? "/" : "") : @".\" + f.Name, f.IsFolder ? "Folder" : "File"))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static string ForPowerShell(Offers offers, TabCompletion.Typed typed)
    {
        if (offers.IsFile) return Convert.ToBase64String("files"u8);
        var lines = offers.All.Select(o => (Word: typed.Quote == '\0' && o.Text.StartsWith('-') ? o.Text : TabCompletion.ForPowerShell(o.Text, typed.Quote), o.Text, o.About)).Where(o => o.Word is not null).ToList();
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join('\n', lines.Select(l => $"={l.Word}\t{l.Text}\t{(l.About.Length > 0 ? l.About : l.Text)}"))));
    }

    private static string ForBash(Offers offers, TabCompletion.Typed typed, string replaced)
    {
        if (offers.IsFile) return "+default\n";
        // Bash replaces only what follows a quote or a sign such as : and leaves what stands before it.
        if (!typed.Raw.EndsWith(replaced, StringComparison.Ordinal)) return "";
        var before = "x " + typed.Raw[..^replaced.Length];
        var start = TabCompletion.Read(before, before.Length, isBash: true);
        if (!start.IsCertain) return "";
        var (kept, rest) = (start.Last, typed.Last.Length < start.Last.Length ? "" : typed.Last[start.Last.Length..]);
        var texts = offers.All.Select(o => o.Text).Where(t => TabCompletion.IsKept(t) && t.Length > kept.Length && t.StartsWith(kept, StringComparison.OrdinalIgnoreCase)).Select(t => t[kept.Length..])
            .Where(t => TabCompletion.ForBash(t, typed.Quote) is not null).ToList();
        // It puts in what all begin with, and capitals count there. That must not be less than what is typed.
        if (texts.Count > 1 && TabCompletion.Common(texts) < rest.Length) texts = [.. texts.Where(t => t.StartsWith(rest, StringComparison.Ordinal))];
        var words = typed.Quote == '\0' ? TabCompletion.ForBash(texts) : texts;
        // A folder goes on.
        return (words is [var only] && only.EndsWith('/') ? "+nospace\n" : "") + string.Concat(words.Select(w => $"={w}\n"));
    }
}
