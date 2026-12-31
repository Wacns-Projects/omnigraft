using OmniGraft.Core;

/// <summary>Tags, note, order, short command and project folders of an account. Each hands back what to say.</summary>
internal static class AccountCommands
{
    public const string TagsUsage = "omnigraft tags <app> <name> [\"<tag>, <tag>\" [--add|--remove] | --clear]", NoteUsage = "omnigraft note <app> <name> [\"<text>\" | --clear]",
        MoveUsage = "omnigraft move <app> <name> --before <name>|--after <name>|--first|--last", AliasUsage = "omnigraft alias [--json], omnigraft alias <app> <name> [<word> [--yes] | --remove], omnigraft alias <word> --remove, or omnigraft alias omnigraft [--yes | --remove]",
        ProjectUsage = "omnigraft project [--json], omnigraft project <app> <name> [<folder>], or omnigraft project <app> --remove [<folder>]";

    public const string AddUsage = "omnigraft add <app> <name> [--folder <folder>]";

    /// Says what is in the folder before it is added, as each line is written when it comes.
    public static IEnumerable<string> AddFolder(AccountStore store, Input input, string folder)
    {
        var its = store.LookAtFolder(App(input), Path.GetFullPath(folder));
        yield return $"This folder will be used where it is: {its.Folder}";
        if (its.IsProfile) yield return "It is one of the Claude app's window. Claude Code gets a folder of its own.";
        else yield return $"In it: {string.Join(", ", new[] { its.Conversations == 1 ? "1 conversation" : $"{its.Conversations} conversations", its.HasSettings ? "settings" : "", its.HasSignIn ? "a sign-in" : "no sign-in" }.Where(t => t.Length > 0))}.";
        var account = store.UseFolder(its.App, input.Words[1], its.Folder);
        yield return $"Added {Title(account)}. OmniGraft doesn't move, copy or change anything in the folder, and never deletes it.";
        if (AppParts.HasDesktop(its.App) && !its.IsProfile) yield return $"The window of {Providers.Label(its.App)} gets a folder of its own, where you sign in once more.";
        if (its.IsProfile || !its.HasSignIn) yield return $"To sign in, run 'omnigraft login {Providers.Key(account.Provider)} {account.Name}'.";
    }

    private static Provider App(Input input)
    {
        try { return Providers.Parse(input.Words[0]); }
        catch (GraftException e) { throw new UsageError(e.Message); }
    }

    private static Account Find(AccountStore store, Input input) => store.Find(App(input), input.Words[1]);
    private static string Title(Account a) => $"{Providers.Label(a.Provider)} ({a.Name})";
    private static void Refuse(bool isWrong, string usage) { if (isWrong) throw new UsageError($"Usage: {usage}"); }

    public static IEnumerable<string> Tags(AccountStore store, Input input, Account? shown = null)
    {
        var account = Find(store, input);
        var text = input.Words.ElementAtOrDefault(2);
        Refuse(input.Options.Count > 1 || input.Options.Count > 0 && input.Has("--clear") == (text is not null), TagsUsage);
        if (text is not null || input.Has("--clear"))
        {
            var known = store.All().SelectMany(a => a.Tags).Distinct(AccountTags.Same).ToList();
            // The window has no room for more than this in one tag. Rather than cut it, as nobody would see that here.
            if ((text ?? "").Split(',', ';', '\n').Any(t => t.Trim().TrimStart('#').Length > ChatNote.LongestTag)) throw new GraftException($"A tag has at most {ChatNote.LongestTag} characters. Nothing was changed.");
            account = store.ChangeTags(account.Provider, account.Name, own =>
            {
                var typed = AccountTags.In(text ?? "", own, known, int.MaxValue);
                return input.Has("--add") ? [.. own, .. typed.Except(own, AccountTags.Same)] : input.Has("--remove") ? [.. own.Except(typed, AccountTags.Same)] : typed;
            }, shown);
        }
        var tags = store.TagsOf(account);
        return [tags.Count == 0 ? $"{Title(account)} has no tags." : $"{Title(account)}: {string.Join(", ", tags)}"];
    }

    public static IEnumerable<string> Note(AccountStore store, Input input, Account? shown = null)
    {
        var account = Find(store, input);
        var text = input.Words.ElementAtOrDefault(2);
        Refuse(input.Has("--clear") && text is not null, NoteUsage);
        if (text is not null || input.Has("--clear")) account = store.ChangeNote(account.Provider, account.Name, text, shown);
        return [account.Note is { } note ? $"{Title(account)}: {note}" : $"{Title(account)} has no note."];
    }

    public static IEnumerable<string> Move(AccountStore store, Input input, string? before, string? after)
    {
        Refuse(input.Options.Count + (before is null ? 0 : 1) + (after is null ? 0 : 1) != 1, MoveUsage);
        var account = Find(store, input);
        List<Account> Own() => store.All().Where(a => a.Provider == account.Provider && !a.IsDefault).ToList();
        var beside = before ?? after ?? (input.Has("--first") ? Account.DefaultName : Own().LastOrDefault()?.Name ?? Account.DefaultName);
        store.Move(account.Provider, account.Name, beside, before is null);
        var own = Own();
        return [$"{Title(account)} is now number {own.FindIndex(a => a.Name == account.Name) + 1} of {own.Count} in your own order."];
    }

    /// Asks on the error stream, so that the question is seen and stays out of what is captured. Null when nobody could see or answer it.
    public static Func<string, bool>? Asker(bool isInputRedirected, bool isErrorRedirected, TextReader input, TextWriter error) => isInputRedirected || isErrorRedirected ? null : question =>
    {
        error.Write(question + " Type yes to agree: ");
        return input.ReadLine()?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) == true;
    };

    /// <param name="agrees">Asks the person, or null when nobody is there.</param>
    public static IEnumerable<string> Alias(AccountStore store, Input input, string program, Func<string, bool>? agrees)
    {
        var shorts = new ShortCommands(store);
        if (input.Words.Length == 0)
        {
            Refuse(input.Options.Count > 0, AliasUsage);
            var (all, its) = (shorts.All(), shorts.LookAtItself());
            if (all.Count == 0 && its.Word.Length == 0) return ["There are no short commands. To make one: omnigraft alias <app> <name> <word>"];
            return [.. Table.Lines(["COMMAND", "APP", "NAME", "STATE"], (its.Word.Length == 0 ? [] : new[] { new[] { its.Word, "-", "-", State(its) } }).Concat(all.Select(c => new[] { c.Word, c.Account is { } a ? Providers.Label(a.Provider) : "-", c.Account?.Name ?? "-", c.Account is { } whose ? State(shorts.Look(whose)) : "its account is gone" }))), .. all.Any(c => c.Account is null) ? ["To take one away whose account is gone: omnigraft alias <word> --remove"] : Array.Empty<string>()];
        }
        if (input.Words is [var only] && only.Equals(ShortCommands.Itself, StringComparison.OrdinalIgnoreCase)) return AliasItself(shorts, input, program, agrees);
        // The apps have no hyphen in their names, and every word has one.
        if (input.Words is [var word] && word.Contains('-') && input.Has("--remove") && input.Options.Count == 1)
            return [shorts.RemoveWord(word) is { } gone ? $"Removed the short command {gone}." : throw new GraftException($"There is no short command {word}. To see them: omnigraft alias")];
        Refuse(input.Words.Length == 1 || input.Has("--remove") && input.Options.Count + input.Words.Length != 3 || input.Has("--yes") && input.Words.Length != 3, AliasUsage);
        var account = Find(store, input);
        if (input.Has("--remove"))
        {
            return [shorts.Remove(account) is { } its ? $"Removed the short command {its}." : $"{Title(account)} has no short command."];
        }
        if (input.Words.Length == 2)
        {
            var now = shorts.Look(account);
            return [now.Word.Length == 0 ? $"{Title(account)} has no short command. To make one: omnigraft alias {Providers.Key(account.Provider)} {account.Name} {now.Suggested}" : $"{Title(account)}: {now.Word}, {State(now)}"];
        }
        var made = shorts.Set(account, input.Words[2], program);
        var look = shorts.Look(account);
        List<string> said = [$"{made} starts {Apps.CliName(account.Provider)} as {Title(account)}."];
        if (look.Problem is { } problem) said.Add(problem);
        return [.. said, .. Reach(shorts, look, made, input, agrees)];
    }

    /// The word omnigraft itself, so that what the help says can be typed anywhere.
    private static IEnumerable<string> AliasItself(ShortCommands shorts, Input input, string program, Func<string, bool>? agrees)
    {
        Refuse(input.Options.Count > 1, AliasUsage);
        if (input.Has("--remove")) return [shorts.RemoveItself() ? "Removed the word omnigraft." : "OmniGraft didn't make the word omnigraft known, so there is nothing to remove."];
        if (shorts.LookAtItself() is { Word: "", Elsewhere: { } file }) return [$"Terminals find omnigraft already: {file}"];
        shorts.SetItself(program);
        var look = shorts.LookAtItself();
        return look.IsFound ? ["omnigraft works in every terminal you open from now on."] : Reach(shorts, look, ShortCommands.Itself, input, agrees);
    }

    /// Asks before the PATH is changed.
    private static IEnumerable<string> Reach(ShortCommands shorts, ShortLook look, string word, Input input, Func<string, bool>? agrees)
    {
        if (look.IsFound) return [];
        if (!look.CanAdd) return [$"Terminals don't find it yet. This OmniGraft has a folder of its own, so it leaves your PATH alone. Add this folder to it yourself: {look.Folder}"];
        if (!input.Has("--yes") && agrees?.Invoke($"Terminals don't find it yet. This folder would be added at the end of your PATH, and nothing else in it changes: {look.Folder}\nThe last short command you remove takes it out again.") != true)
            return [$"Your PATH wasn't changed, so terminals don't find it yet. To add {look.Folder}, run this again with --yes."];
        shorts.AddToPath();
        return [$"Added {look.Folder} to your PATH. Open a new terminal to use {word}."];
    }

    private static string State(ShortLook look) => look.Problem ?? (look.IsFound ? "ready" : "not in your PATH");

    public static object AliasList(AccountStore store, Input input)
    {
        Refuse(input.Words.Length > 0 || input.Options.Count > 1, AliasUsage);
        var shorts = new ShortCommands(store);
        var its = shorts.LookAtItself();
        // Belongs to no account, so nobody can miss one.
        var itself = its.Word.Length == 0 ? [] : new[] { new AliasLine(its.Word, null, null, null, shorts.Folder, its.IsFound, its.Problem) };
        return itself.Concat(shorts.All().Select(c => c.Account is { } a && shorts.Look(a) is var look
            ? new AliasLine(c.Word, Providers.Key(a.Provider), a.Name, true, shorts.Folder, look.IsFound, look.Problem)
            : new AliasLine(c.Word, null, null, false, shorts.Folder, its.IsFound, "Its account is gone."))).ToList();
    }

    /// As --json gives it to other programs, so the names stay.
    private sealed record AliasLine(string Command, string? App, string? Name, bool? AccountExists, string Folder, bool InPath, string? Problem);

    public const string PreferUsage = "omnigraft prefer [<app> <name>], or omnigraft prefer <app> --remove";

    public static IEnumerable<string> Prefer(AccountStore store, Input input)
    {
        var preferred = new PreferredAccounts(store);
        if (input.Words.Length == 0)
        {
            Refuse(input.Options.Count > 0, PreferUsage);
            var all = Enum.GetValues<Provider>().Select(preferred.Of).OfType<Account>().ToList();
            return all.Count == 0 ? ["You prefer no account. To choose one: omnigraft prefer <app> <name>"] : all.Select(Title);
        }
        Refuse(input.Words.Length != (input.Has("--remove") ? 1 : 2), PreferUsage);
        if (input.Has("--remove")) return [preferred.Clear(App(input)) ? "You prefer none any more." : "You preferred none."];
        var account = Find(store, input);
        preferred.Choose(account);
        var key = Providers.Key(account.Provider);
        return [$"'omnigraft run {key}' and 'omnigraft open {key}' use {Title(account)} when you name none. A project folder tied to another account comes first for 'run'."];
    }

    public static IEnumerable<string> Project(AccountStore store, Input input, string here)
    {
        var projects = new ProjectFolders(store);
        if (input.Words.Length == 0)
        {
            Refuse(input.Options.Count > 0, ProjectUsage);
            var all = projects.All();
            return all.Count == 0 ? ["No folder is tied to an account. To tie this one: omnigraft project <app> <name>"]
                : Table.Lines(["APP", "NAME", "FOLDER"], all.Select(p => new[] { Providers.Label(p.App), p.Account is null ? p.Name + " (gone)" : p.Name, p.Folder }));
        }
        var removes = input.Has("--remove");
        Refuse(input.Words.Length != (removes ? 1 : 2) && input.Words.Length != (removes ? 2 : 3), ProjectUsage);
        var folder = Path.GetFullPath(input.Words.ElementAtOrDefault(removes ? 1 : 2) ?? here, here);
        if (!removes)
        {
            var account = Find(store, input);
            var (tied, from) = projects.Tie(account, folder);
            return [$"{tied} is tied to {Title(account)}.{(from.Count == 0 ? "" : $" It was tied to '{string.Join("' and '", from)}' until now.")} In it and in all below it, 'omnigraft run {Providers.Key(account.Provider)}' uses this account when you name none."];
        }
        var app = App(input);
        if (projects.Untie(app, folder)) return [$"{folder} isn't tied to an account of {Providers.Label(app)} any more."];
        return [$"{folder} itself isn't tied to an account of {Providers.Label(app)}." + (projects.At(app, folder) is { } above ? $" {above.Folder} above it is, to '{above.Name}'." : "")];
    }

    public static object ProjectList(AccountStore store, Input input)
    {
        Refuse(input.Words.Length > 0 || input.Options.Count > 1, ProjectUsage);
        return new ProjectFolders(store).All().Select(p => new { app = Providers.Key(p.App), name = p.Name, folder = p.Folder, accountExists = p.Account is not null }).ToList();
    }

    /// A name can't begin with a hyphen, so what does is for the vendor's command. Whoever names an account gets that one.
    public static (Account Account, string[] Arguments, string? Why) WhomToRun(AccountStore store, Provider app, string[] rest, string here)
    {
        static string[] After(string[] words) => words is ["--", .. var after] ? after : words;
        if (rest.Length > 0 && !rest[0].StartsWith('-'))
            try { return (store.Find(app, rest[0]), After(rest[1..]), null); }
            catch (GraftException e) when (IsTied(store, app, here) && !IsListed(store, app, rest[0]))
            {
                var typed = rest[0].Any(c => !char.IsLetterOrDigit(c)) ? "..." : rest.Length > 1 ? rest[0] + " ..." : rest[0];
                throw new GraftException($"{e.Message} To hand '{rest[0]}' to {Apps.CliName(app)} without naming an account, put -- before it: omnigraft run {Apps.CliName(app)} -- {typed}");
            }
        var (account, folder) = new ProjectFolders(store).For(app, here);
        return (account, After(rest), folder is null ? $"Using {Title(account)}, which you prefer." : $"Using {Title(account)}, because {folder} is tied to it.");
    }

    private static bool IsListed(AccountStore store, Provider app, string name) => store.All().Any(a => a.Provider == app && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    private static bool IsTied(AccountStore store, Provider app, string here)
    {
        try { return new ProjectFolders(store).At(app, here) is not null || new PreferredAccounts(store).Of(app) is not null; }
        catch (GraftException) { return false; }
    }

    public static IEnumerable<string> AfterRename(AccountStore store, Account account) =>
        ShortOf(store, account) is { } word ? [$"Its short command is still {word}. Another one: omnigraft alias {Providers.Key(account.Provider)} {account.Name} <word>"] : [];

    private static string? ShortOf(AccountStore store, Account account)
    {
        try { return new ShortCommands(store).Look(account).Word is { Length: > 0 } word ? word : null; }
        // The renaming itself worked.
        catch (GraftException) { return null; }
    }

    public static IEnumerable<string> AfterRemove(AccountStore store, Account account)
    {
        try
        {
            // Those that were another account's before have no account now either, but another name.
            var left = new ProjectFolders(store).All().Where(p => p.App == account.Provider && p.Account is null && p.Name == account.Name).ToList();
            return left.Count == 0 ? [] : [$"Still tied to it: {string.Join(", ", left.Select(p => p.Folder))}. 'omnigraft run' won't start there without a name until you tie {(left.Count == 1 ? "it" : "them")} to another account or untie {(left.Count == 1 ? "it" : "them")} with 'omnigraft project'."];
        }
        catch (GraftException) { return []; }
    }
}
