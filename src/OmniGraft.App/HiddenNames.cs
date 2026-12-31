using System.Text.RegularExpressions;
using System.Windows;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What stands for the names of accounts while others can see the screen. An account keeps its number for as long as OmniGraft runs, so that
/// “Claude 2” is the same one everywhere. Only for what is shown: what is saved, sent or run has the real names. Used from every thread.
/// A sentence of ours asks here for the name of the account it is about (Name, WithApp, FullName) and is never searched for names afterwards. What comes
/// from elsewhere goes through the one that fits: Own for a few words a person wrote, Folder for a path, Said for a message.</summary>
internal static partial class HiddenNames
{
    internal static string Unclear => Phrase.Of("hidden name");
    internal static string Email => Phrase.Of("hidden email");

    private sealed record Known(Provider App, string Name, int Number);
    private static readonly Lock gate = new();
    private static readonly Dictionary<(Provider, string), int> numbers = [];
    private static readonly List<Known> known = [];
    private static MainModel? model;
    /// Made again when there is another name. One that is taken away stays, as old messages can have it.
    private static Patterns? patterns;

    /// The folders of accounts that were removed, whose names nobody but OmniGraft gave them.
    private static readonly Dictionary<(Provider, string), int> removed = [];

    /// Whose setting counts. Without one nothing is hidden.
    public static void Follow(MainModel? its)
    {
        lock (gate) { numbers.Clear(); known.Clear(); removed.Clear(); (patterns, model) = (null, its); }
        if (its is not null) Learn(its, its.AllRows.Select(r => r.Account));
    }

    public static bool Hides => model is { Settings.HideNames: true };

    /// The oldest gets the first number, whatever the order on screen is.
    public static void Learn(MainModel from, IEnumerable<Account> accounts)
    {
        if (from != model) return;
        foreach (var account in accounts.Where(a => !IsOwn(a)).OrderBy(a => a.Created).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)) NumberOf(account);
    }

    /// Such an account has no number any more, so its name is only taken out.
    public static void LearnRemoved(MainModel from, IEnumerable<LeftSpace> folders)
    {
        if (from != model) return;
        lock (gate)
            foreach (var its in folders.SelectMany(f => FolderNames(f.App, f.Folder).Append(f.Name).Select(n => new Known(f.App, n, 0))))
                if (!known.Contains(its)) { known.Add(its); patterns = null; }
    }

    /// Keeps its number like an account, so that nobody deletes another one than they mean.
    public static string RemovedFolder(LeftSpace left) => Hides ? Phrase.Of($"Folder {NumberOf(left)} of a removed {Providers.Label(left.App)} account") : Phrase.Of($"Folder “{left.Name}” of a removed {Providers.Label(left.App)} account");
    public static string OpenRemoved(LeftSpace left) => Hides ? Phrase.Of($"Open the folder {NumberOf(left)} of a removed {Providers.Label(left.App)} account") : Phrase.Of($"Open the folder “{left.Name}” of a removed {Providers.Label(left.App)} account");
    public static string DeleteRemoved(LeftSpace left) => Hides ? Phrase.Of($"Delete the folder {NumberOf(left)} of a removed {Providers.Label(left.App)} account") : Phrase.Of($"Delete the folder “{left.Name}” of a removed {Providers.Label(left.App)} account");

    private static int NumberOf(LeftSpace left)
    {
        lock (gate)
        {
            var key = (left.App, left.Folder.ToUpperInvariant());
            if (!removed.TryGetValue(key, out var number)) removed[key] = number = removed.Keys.Count(k => k.Item1 == left.App) + 1;
            return number;
        }
    }

    private static int NumberOf(Account account)
    {
        lock (gate)
        {
            var key = (account.Provider, (account.DataDir ?? account.HomeDir ?? account.Name).ToUpperInvariant());
            if (!numbers.TryGetValue(key, out var number)) numbers[key] = number = numbers.Keys.Count(k => k.Item1 == account.Provider) + 1;
            // An account that was renamed has two. After a restart, only its folder still has the old one.
            foreach (var its in FolderNames(account).Prepend(account.Name).Where(n => n.Length > 0).Select(n => new Known(account.Provider, n, number)))
                if (!known.Contains(its)) { known.Add(its); patterns = null; }
            return number;
        }
    }

    /// OmniGraft names the folder of an account after it, and ends the one of an imported account with six signs of its own.
    private static IEnumerable<string> FolderNames(Account account) => FolderNames(account.Provider, account.DataDir, account.HomeDir);
    private static IEnumerable<string> FolderNames(Provider app, params string?[] folders) => folders.Where(f => f is not null)
        .Select(f => OwnFolder().Match(f!)).Where(m => m.Success && m.Groups["app"].Value.Equals(Providers.Key(app), StringComparison.OrdinalIgnoreCase))
        .SelectMany(m => new[] { m.Groups["name"].Value, m.Groups["start"].Value }).Distinct();
    [GeneratedRegex(@"\\profiles\\(?<app>[^\\]+)\\(?<name>(?<start>[^\\]+?)(-[0-9a-f]{6})?)(\\|$)", RegexOptions.IgnoreCase)]
    private static partial Regex OwnFolder();

    /// The app's own account, whose name is no secret.
    private static bool IsOwn(Account account) => account is { IsDefault: true, IsExport: false };
    private static string Neutral(Provider app, int number) => number == 0 ? Unclear : $"{Providers.Label(app)} {number}";

    public static string Name(Account account) => IsOwn(account) ? Phrase.Of("Default", "an account") : Hides ? Neutral(account.Provider, NumberOf(account)) : account.Name;
    /// The app and the name, where the app isn't said otherwise. Between stands what separates them.
    public static string WithApp(Account account, string between = " ", string? usual = null) =>
        Hides && !IsOwn(account) ? Name(account) : Providers.Label(account.Provider) + between + (IsOwn(account) && usual is not null ? usual : Name(account));
    public static string FullName(Account account) => IsOwn(account) ? Phrase.Of($"{Providers.Label(account.Provider)} default account")
        : Hides ? Phrase.Of($"{Providers.Label(account.Provider)} account {NumberOf(account)}") : Phrase.Of($"{Providers.Label(account.Provider)} account {account.Name}");
    /// What goes on its square. Initials can be those of a person.
    public static string Letter(Account account) => !Hides ? AccountMark.LetterOf(account) : IsOwn(account) ? "D" : $"{NumberOf(account)}";
    /// Whether it shows a person is not known, so none is shown while names are hidden.
    public static string? Picture(Account account) => Hides ? null : account.Picture;
    /// For what was kept with the real name, such as a notification from the night. The key is that of its account, as another one can have had the name before.
    /// What an older version kept has none.
    public static string Name(Provider app, string real, string? key)
    {
        if (key is not null && key == Figures.KeyOf(Account.Default(app))) return Phrase.Of("Default", "an account");
        // No other account can have this name.
        if (!Hides) return real == Account.DefaultName ? Phrase.Of("default", "an account") : real;
        lock (gate)
        {
            if (key is not null) return Neutral(app, numbers.GetValueOrDefault((app, key.ToUpperInvariant())));
            var fits = known.Where(k => k.App == app && k.Number > 0 && k.Name.Equals(real, StringComparison.OrdinalIgnoreCase)).Select(k => k.Number).Distinct().ToList();
            return real == Account.DefaultName ? fits.Count == 0 ? Phrase.Of("default", "an account") : Unclear : Neutral(app, fits.Count == 1 ? fits[0] : 0);
        }
    }
    /// For an icon that is made from the name.
    public static Account ForPicture(Account account) => Hides && !IsOwn(account) ? account with { Name = $"{NumberOf(account)}", Initials = null, Picture = null } : account;

    /// What a person wrote, such as the title of a conversation or a tag: without the names in it, also as a part of “client-acme”, and without email addresses.
    /// A name of one letter that is a word as well stays.
    public static string Own(string text)
    {
        if (!Hides || text.Length == 0) return text;
        var its = Made();
        return its.Words.Replace(its.Clear.Replace(Emails().Replace(text, Email), Replace), Replace);
    }

    /// A folder or a file, or a part of its path. In a longer word a name can't be told from the rest, so all of that part is left out.
    public static string Folder(string path)
    {
        if (!Hides || path.Length == 0) return path;
        var its = Made();
        return Part().Replace(path, part =>
        {
            // The letter of a disk.
            if (part is { Index: 0, Length: 2 } && part.Value[1] == ':') return part.Value;
            var before = path[..part.Index];
            var clean = its.Parts.Replace(Emails().Replace(part.Value, Email), m => NeutralOf(m.Value, before) ?? m.Value);
            return its.Glued.IsMatch(its.Parts.Replace(part.Value, "\n")) ? Unclear : clean;
        });
    }

    /// A message from elsewhere, such as an error with a folder in it. When a name may be left in it, this other wording stands in its place.
    public static string Said(string text, string instead)
    {
        if (!Hides || text.Length == 0) return text;
        var its = Made();
        text = Emails().Replace(text, Email);
        // Between quotes there can be the title of a conversation.
        var rest = its.Clear.Replace(Quoted().Replace(text, "“”"), "\n");
        if (its.Words.IsMatch(rest) || InPath().Matches(rest).Any(p => its.Glued.IsMatch(p.Value))) return instead;
        return its.Clear.Replace(Quoted().Replace(text, m => $"“{(NeutralOf(m.Groups[1].Value, "") is { } name ? name : InPath().IsMatch(m.Value) ? Folder(m.Groups[1].Value) : Own(m.Groups[1].Value))}”"), Replace);
    }

    /// A message that leaves OmniGraft, whatever stands on screen: also in a window that was opened with its real names. Better a sentence with a word too few than a name.
    public static string Copied(string text) => !Hides ? text : Said(text, "") is { Length: > 0 } said ? said
        : InPath().Replace(Own(text), part => Made().Glued.IsMatch(part.Value) ? part.Value[0] + Unclear : part.Value);

    /// A notification from before, of which each line can begin with a name.
    public static string Notice(string text) => !Hides ? text : string.Join("\n", text.Split('\n').Select(line =>
        line.IndexOf(": ", StringComparison.Ordinal) is > 0 and var at && NeutralOf(line[..at], "") is { } name ? name + Own(line[at..]) : Own(line)));

    /// Whether a text that a person wrote would be changed.
    public static bool Has(string text) => Own(text) != text;

    /// Clear is where nothing but a name can stand: between quotes or brackets, after “account”, and in a path. Words is anywhere as a whole word, Parts the same
    /// in a part of a path, and Glued inside a longer word.
    private sealed record Patterns(Regex Clear, Regex Words, Regex Parts, Regex Glued);

    private static Patterns Made()
    {
        lock (gate)
        {
            if (patterns is { } made) return made;
            // The name of an app says nothing about whose account it is, and the longest name goes first, as it can begin with a shorter one.
            var names = known.Select(k => k.Name).Distinct(StringComparer.OrdinalIgnoreCase).Where(n => !Enum.GetValues<Provider>().Any(p => n.Equals(Providers.Label(p), StringComparison.OrdinalIgnoreCase) || n.Equals(Providers.Key(p), StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(n => n.Length).ToList();
            string Any(IEnumerable<string> its) => its.Select(Regex.Escape).ToList() is { Count: > 0 } all ? $"(?<name>{string.Join('|', all)})" : "(?<name>(?!))";
            // A number alone could be anything.
            var sure = names.Where(n => n.Any(char.IsLetter)).ToList();
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            const string from = @"(?<![\p{L}\p{M}\p{N}])", to = @"(?![\p{L}\p{M}\p{N}])";
            var (any, part, apps) = (Any(names), Any(sure), string.Join('|', Enum.GetValues<Provider>().Select(p => Regex.Escape(Providers.Label(p)))));
            return patterns = new(
                new($@"(?<=“){any}(?=”)|(?<=‘){any}(?=’)|(?<='){any}(?=')|(?<=""){any}(?="")|(?<=\(){any}(?=\))|(?<=\baccount ){any}{to}|(?<=\\){any}(?=[\\/]|$)|(?<=[\\/][^\\/\s,;:“”""']*){from}{part}{to}", options),
                // An app before it is said by what stands for the name.
                new($@"{from}(?:(?<app>{apps}):? )?{Any(sure.Where(n => n.Length > 1 || !IsWord(n)))}{to}(?!:[\\/])", options),
                new($@"^{any}$|{from}{part}{to}", options), new(Any(sure.Where(n => n.Length >= 4)), options));
        }
    }

    /// Nobody can tell from it that there is an account of that name.
    private static bool IsWord(string name) => name.ToUpperInvariant() is "A" or "I";

    private static string Replace(Match match)
    {
        var (app, before) = (match.Groups["app"].Value, match.Result("$`"));
        if (NeutralOf(match.Groups["name"].Value, app.Length > 0 ? app : before) is not { } name) return match.Value;
        if (app.Length > 0) return name.StartsWith(app, StringComparison.OrdinalIgnoreCase) ? name : $"{app} {name}";
        // "Claude account 1", as FullName has it.
        var at = name.LastIndexOf(' ');
        return at > 0 && before.EndsWith($"{name[..at]} account ", StringComparison.OrdinalIgnoreCase) ? name[(at + 1)..] : name;
    }

    /// Two apps can have an account of the same name. What stands before it, such as a path, can say which it is.
    private static string? NeutralOf(string name, string before)
    {
        lock (gate)
        {
            var its = known.Where(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (its.Count == 0) return null;
            // One that is there goes before one that was removed.
            if (its.Any(k => k.Number > 0)) its.RemoveAll(k => k.Number == 0);
            if (its.Where(k => before.Equals(Providers.Label(k.App), StringComparison.OrdinalIgnoreCase) || before.EndsWith($@"\{Providers.Key(k.App)}\", StringComparison.OrdinalIgnoreCase)
                || before.EndsWith($"{Providers.Label(k.App)} account ", StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } said) its = said;
            return its.Select(k => (k.App, k.Number)).Distinct().Count() == 1 ? Neutral(its[0].App, its[0].Number) : Unclear;
        }
    }

    [GeneratedRegex(@"[\w.+%-]+@[\w-]+(\.[\w-]+)+")]
    private static partial Regex Emails();
    [GeneratedRegex(@"[^\\/]+")]
    private static partial Regex Part();
    [GeneratedRegex(@"[\\/][^\\/\s]+")]
    private static partial Regex InPath();
    [GeneratedRegex("“([^”]*)”")]
    private static partial Regex Quoted();

    /// Asked before a window whose purpose is the real name, a tag, a folder or a command. Replaced by tests, which can't answer.
    internal static Func<Window?, string, bool> Confirm { get; set; } = (owner, text) => QuestionBox.Asks(owner, text, Phrase.Of("Names are hidden"), MessageBoxImage.Question);

    public static bool MayShowReal(Window? owner) => !Hides || Confirm(owner, Phrase.Of("This window shows real names, folders or notes, which others could see on your screen.\n\nOpen it anyway?"));
}
