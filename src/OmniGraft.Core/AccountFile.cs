using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>What importing would do with one account of a file.</summary>
public enum OfferKind
{
    /// Adds it.
    New,
    /// Puts its login back into an account that is in the list without one.
    Login,
    /// Nothing: it is here already.
    Known,
}

/// <summary>One account in a file, after everything about it was checked. What is imported is this, not the file read again.</summary>
public sealed class AccountOffer
{
    public required Provider App { get; init; }
    /// The person can change it before the import.
    public required string Name { get => name!; set => (name, first) = (value, first ?? value); }
    private string? name, first;
    internal bool IsRenamed => name != first;
    /// As in Account, for the name it has at first.
    internal bool? NameFromEmail { get; init; }
    public OfferKind Kind { get; init; }
    /// The first tag, and the others, one on each line.
    public string? Group { get; init; }
    public string? MoreTags { get; init; }
    public IReadOnlyList<string> Tags => AccountTags.Of(Group, MoreTags);
    public string? Note { get; init; }
    /// What is on its square, as AccountMarks allows it.
    public string? Initials { get; init; }
    public string? Colour { get; init; }
    public string? ReadFrom { get; init; }
    /// Only what the file says.
    public string? Email { get; init; }
    public bool HasLogin { get; init; }
    /// What the person should know about it, or nothing.
    public string Remark { get; init; } = "";
    /// Whether it is ticked at first.
    public bool Suggested { get; init; } = true;
    internal Account? Here { get; init; }
    internal string? Source { get; init; }
    internal CodexLogin? Login { get; init; }
    /// The same for another app: what goes into its file.
    internal JsonObject? Other { get; init; }
    /// The copy it takes the place of, as it was when the file was looked at.
    internal CodexLogin? Older { get; init; }
    /// It would replace a login that may be another one. Only for somebody who chooses it.
    public bool IsGuess { get; init; }
}

/// <summary>What was saved: how many accounts, and those whose login is in the file.</summary>
public sealed record SavedAccounts(int Count, IReadOnlyList<Account> Logins)
{
    /// Those with a login that couldn't go along, and why. They were saved without it, and their checks go on here.
    public IReadOnlyList<(Account Account, string Why)> Without { get; init; } = [];
}

/// <summary>The file has a password, and none was given.</summary>
public sealed class PasswordNeeded() : GraftException(Phrase.Of("This file has a password."));

/// <summary>Accounts in a file, for another PC. Without a password it has only names and what the person wrote about them.
/// Logins go in only behind a password, and then nothing in the file can be read without it.</summary>
public static partial class AccountFile
{
    private const string Format = "omnigraft-accounts", Kdf = "PBKDF2-SHA256", Cipher = "AES-256-GCM", FromFile = "omnigraft-file:";
    private const int Version = 1, NewerVersion = 2, LoginVersion = 3, Rounds = 600_000, LongestFile = 4 << 20, MostAccounts = 50, SaltSize = 16, NonceSize = 12, TagSize = 16;
    public const int ShortestPassword = 12;
    public const string Ending = ".omnigraft-accounts";

    [GeneratedRegex(@"\A[0-9a-f]{32}\z", RegexOptions.CultureInvariant)] private static partial Regex Id();

    public static bool IsName(string name) => AccountStore.IsName(name);

    /// Those that can be saved: the apps' own accounts have no name of their own, and a folder of another tool stays on its PC.
    public static bool CanSave(Account account) => account is { IsDefault: false, LimitsOnly: false, IsPlace: false, IsExport: false };

    /// The same each time an account is saved, and after it was imported elsewhere.
    public static string IdOf(Account account) => account.Source?.StartsWith(FromFile, StringComparison.Ordinal) == true ? account.Source[FromFile.Length..]
        : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{account.Provider}|{account.Created.UtcTicks}|{account.DataDir!.ToUpperInvariant()}")))[..32];

    /// What the person made of an account, and nothing of its folders or sign-ins. A backup has the same.
    internal static JsonObject Entry(Account account)
    {
        var entry = new JsonObject { ["id"] = account.IsDefault ? Account.DefaultName : IdOf(account), ["app"] = Providers.Key(account.Provider), ["name"] = account.Name };
        if (account.Group is not null) entry["group"] = account.Group;
        // OmniGraft before 0.7 passes over them.
        if (account.MoreTags is not null) entry["tags"] = new JsonArray([.. account.MoreTags.Split('\n').Select(t => (JsonNode)t)]);
        if (account.Note is not null) entry["note"] = account.Note;
        if (account.Initials is not null) entry["initials"] = account.Initials;
        if (account.Colour is not null) entry["colour"] = account.Colour;
        if (account.NameFromEmail is { } fromEmail) entry["nameFromEmail"] = fromEmail;
        if (LimitSource.Known(account.ReadFrom) is { } from) entry["readFrom"] = from;
        return entry;
    }

    internal static bool IsId(string id) => Id().IsMatch(id);
    internal static bool IsFromFile(Account account) => account.Source?.StartsWith(FromFile, StringComparison.Ordinal) == true;
    internal static string SourceOf(string id) => FromFile + id;

    /// A password nobody can guess: 25 letters and digits that can't be mistaken for each other.
    public static string NewPassword() => string.Join('-', Enumerable.Range(0, 5).Select(_ => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 5)));

    /// Why a password is too easy to guess, or null. Whoever has the file can try as many as they like.
    public static string? Weakness(string password) =>
        password.Length < ShortestPassword ? Phrase.Count(ShortestPassword, $"Use at least 1 character for the password.", $"Use at least {ShortestPassword:count} characters for the password.")
        : password.Distinct().Count() < 6 || password.All(char.IsAsciiDigit) ? Phrase.Of("This password is too easy to guess. Mix words, letters and digits.")
        : null;

    /// Takes out what would change how the rest of a line is shown, such as a code for the terminal or a turn of the direction of writing.
    public static string Plain(string text) => string.Concat(text.EnumerateRunes().Where(r => !Rune.IsControl(r)
        // These two are a part of some languages and emoji.
        && (r.Value is 0x200C or 0x200D || Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))));

    /// With a password, ChatGPT logins go along, and those accounts are paused here: a login works in one place only, and even
    /// checking the limits can renew it. Replace is for a file the person chose to write over.
    public static SavedAccounts Save(AccountStore store, string file, IReadOnlyList<Account> accounts, string? password, bool replace) =>
        Save(store, file, accounts, password, replace, IsInUse, Launcher.UsualCodexHomes);

    internal static SavedAccounts Save(AccountStore store, string file, IReadOnlyList<Account> accounts, string? password, bool replace, Func<Account, bool> isInUse, IReadOnlyList<string> usualHomes, TimeSpan? wait = null)
    {
        if (accounts.Count == 0) throw new GraftException(Phrase.Of("Choose at least one account."));
        if (accounts.Count > MostAccounts) throw new GraftException(Phrase.Count(MostAccounts, $"At most 1 account fits into one file.", $"At most {MostAccounts:count} accounts fit into one file."));
        if (accounts.FirstOrDefault(a => !CanSave(a)) is { } other) throw new GraftException(Phrase.Of($"{Providers.Label(other.Provider)} ({other.Name}) can’t be exported."));
        if (password is not null && Weakness(password) is { } weak) throw new GraftException(weak);
        if (!replace && Path.Exists(file)) throw new GraftException(Phrase.Of("There is a file with this name already. Choose another name."));
        var (paused, held) = (new List<Account>(), new List<IDisposable?>());
        try
        {
            var (list, logins, without) = (new JsonArray(), new List<Account>(), new List<(Account, string)>());
            foreach (var account in accounts)
            {
                var entry = Entry(account);
                if (password is not null && account.Provider == Provider.ChatGpt && File.Exists(CodexLogin.FileIn(account.HomeDir!)))
                {
                    if (isInUse(account)) throw new GraftException(Phrase.Of($"“{account.Name}” is open. Quit it first, so that its login isn’t renewed after it was saved."));
                    // First, so that no check begins after this. One that runs is waited for, as it could renew the login after it was read.
                    if (store.Pause(account, true)) paused.Add(account);
                    held.Add(LoginUse.Alone(account, wait));
                    try
                    {
                        var login = CodexLogin.Read(CodexLogin.FileIn(account.HomeDir!));
                        if (login.UserOf(store.All().Where(a => a.IsDefault || !Files.Same(a.DataDir!, account.DataDir!)), usualHomes) is { } holder)
                            throw new GraftException(Phrase.Of($"“{holder.Name}” has the same login and would go on using it here."));
                        entry["login"] = login.ToJson();
                        logins.Add(account);
                    }
                    // One that can't go along doesn't keep the others here.
                    catch (GraftException e)
                    {
                        if (paused.Contains(account)) { store.Pause(account, false); paused.Remove(account); }
                        without.Add((account, e.Message));
                    }
                }
                else if (password is not null && account.Provider != Provider.ChatGpt && SavedLogins.Read(account.Provider, account.HomeDir!) is { } its)
                {
                    if (isInUse(account)) throw new GraftException(Phrase.Of($"“{account.Name}” is open. Quit it first, so that its login isn’t renewed after it was saved."));
                    if (store.Pause(account, true)) paused.Add(account);
                    // Again, as a check could renew it until just now.
                    entry["signIn"] = SavedLogins.Read(account.Provider, account.HomeDir!) ?? its;
                    logins.Add(account);
                }
                list.Add((JsonNode)entry);
            }
            // One can have been opened while another was waited for.
            if (logins.FirstOrDefault(isInUse) is { } opened)
                throw new GraftException(Phrase.Of($"“{opened.Name}” was opened meanwhile. Quit it, then try again."));
            // OmniGraft before 0.7.32 would call a file with an app it doesn't know damaged. From this number it says what to do.
            var version = logins.Any(a => a.Provider != Provider.ChatGpt) ? LoginVersion : accounts.Any(a => NewerApps.Has(a.Provider)) ? NewerVersion : Version;
            var bytes = Encoding.UTF8.GetBytes(Document(new() { ["accounts"] = list }, version));
            if (password is not null) bytes = Seal(bytes, password, version);
            Files.WriteAtomic(Files.Full(file), bytes, replace);
            return new(accounts.Count, logins) { Without = without };
        }
        catch (Exception e)
        {
            foreach (var account in paused)
                try { store.Pause(account, false); } catch (GraftException) { } // What went wrong first is what matters.
            if (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) throw new GraftException(Phrase.Of("The file couldn’t be saved there. Choose another folder or name."));
            throw;
        }
        finally { foreach (var one in held) one?.Dispose(); }
    }

    private static bool IsInUse(Account account) => AccountStore.IsOpen(account) || Running.Find(account) is not null
        // A command of the others doesn't hold the login as Codex does with LoginUse.
        || account.Provider != Provider.ChatGpt && new RunningCommands.OneLook().Why(account.HomeDir!) is not null;

    private static string Document(JsonObject rest, int version)
    {
        var all = new JsonObject { ["format"] = Format, ["version"] = version };
        foreach (var (name, value) in rest.ToList()) { rest.Remove(name); all[name] = value; }
        return all.ToJsonString(new() { WriteIndented = true });
    }

    // Everything that says how to open the file is checked with it, so that nobody can weaken it unseen.
    private static byte[] About(byte[] salt, byte[] nonce, int version) => [.. Encoding.UTF8.GetBytes($"{Format}|{version}|{Kdf}|{Rounds}|{Cipher}|"), .. salt, .. nonce];

    private static byte[] KeyOf(string password, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(password.Normalize(NormalizationForm.FormC), salt, Rounds, HashAlgorithmName.SHA256, 32);

    private static byte[] Seal(byte[] plain, string password, int version)
    {
        var (salt, nonce, tag, data) = (RandomNumberGenerator.GetBytes(SaltSize), RandomNumberGenerator.GetBytes(NonceSize), new byte[TagSize], new byte[plain.Length]);
        var key = KeyOf(password, salt);
        try { using var aes = new AesGcm(key, TagSize); aes.Encrypt(nonce, plain, data, tag, About(salt, nonce, version)); }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
        return Encoding.UTF8.GetBytes(Document(new()
        {
            ["kdf"] = Kdf, ["iterations"] = Rounds, ["salt"] = Convert.ToBase64String(salt), ["cipher"] = Cipher,
            ["nonce"] = Convert.ToBase64String(nonce), ["tag"] = Convert.ToBase64String(tag), ["data"] = Convert.ToBase64String(data),
        }, version));
    }

    private static JsonElement Open(JsonElement root, string? password)
    {
        byte[] Bytes(string name, int? size = null) => root.Field(name).Text() is { } text && Convert.FromBase64String(text) is var bytes && (size is null || bytes.Length == size) ? bytes : throw new FormatException();
        // Before the password is tried: a file could ask for years of work.
        if (root.Field("kdf").Text() != Kdf || root.Field("cipher").Text() != Cipher || Number(root, "iterations") != Rounds) throw new FormatException();
        var (salt, nonce, tag, data) = (Bytes("salt", SaltSize), Bytes("nonce", NonceSize), Bytes("tag", TagSize), Bytes("data"));
        if (string.IsNullOrEmpty(password)) throw new PasswordNeeded();
        var (key, plain) = (KeyOf(password, salt), new byte[data.Length]);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, data, tag, plain, About(salt, nonce, Number(root, "version")));
            return StrictJson.Parse(plain);
        }
        catch (CryptographicException) { throw new GraftException(Phrase.Of("The password is wrong, or the file is damaged.")); }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }

    /// Everything in a file that can be imported, checked, without changing anything. Also takes the auth.json of Codex.
    public static IReadOnlyList<AccountOffer> Look(AccountStore store, string file, string? password = null) =>
        Look(store, file, password, Launcher.UsualCodexHomes, Path.Combine(Apps.Local, "Codex Account Switcher"));

    internal static IReadOnlyList<AccountOffer> Look(AccountStore store, string file, string? password, IReadOnlyList<string> usualHomes, string switcher)
    {
        try
        {
            file = Files.Full(file);
            var real = Files.Real(Path.GetDirectoryName(file)!);
            bool IsUnder(string folder) => Files.Same(real, Files.Real(folder)) || Files.IsInside(real, Files.Real(folder));
            if (IsUnder(switcher))
                throw new GraftException(Phrase.Of("This login belongs to Codex Account Switcher. Use Import in OmniGraft’s main window for it, or “omnigraft import codex-switcher --with-logins”."));
            var root = StrictJson.Read(file, LongestFile);
            var isOwn = root.Field("format").Text() == Format;
            // Sign-ins in folders the person added are never looked at, so all that can be told is that they are used there.
            if (!isOwn && (IsUnder(store.Root) || usualHomes.Any(IsUnder) || TokenChoices.Load(store.Root).Places.Any(p => IsUnder(p.Folder))))
                throw new GraftException(Phrase.Of("This file is in a folder that OmniGraft or Codex uses itself, so its login may be in use. Choose one you brought from somewhere else."));
            var all = store.All();
            if (!isOwn) return [LoginOnly(root, file, all, usualHomes)];
            // 0 when it is no number.
            var version = Number(root, "version");
            if (version > LoginVersion) throw new GraftException(Phrase.Of("This file was made by a newer OmniGraft. Update OmniGraft on this PC first."));
            if (version is not (Version or NewerVersion or LoginVersion)) throw new FormatException();
            var isSealed = root.Field("data") is not null;
            if (isSealed)
            {
                root = Open(root, password);
                if (root.Field("format").Text() != Format || Number(root, "version") != version) throw new FormatException();
            }
            if (root.Field("accounts") is not { ValueKind: JsonValueKind.Array } list || list.GetArrayLength() is < 1 or > MostAccounts) throw new FormatException();
            var offers = new List<AccountOffer>();
            foreach (var entry in list.EnumerateArray()) offers.Add(One(entry, isSealed, all, offers, usualHomes));
            return offers;
        }
        catch (Exception e) when (StrictJson.IsDamage(e)) { throw new GraftException(Phrase.Of("This isn’t a file with accounts from OmniGraft, or it is damaged.")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { throw new GraftException(Phrase.Of("The file couldn’t be opened.")); }
    }

    private static AccountOffer One(JsonElement entry, bool isSealed, IReadOnlyList<Account> all, List<AccountOffer> before, IReadOnlyList<string> usualHomes)
    {
        var app = Enum.GetValues<Provider>().Cast<Provider?>().FirstOrDefault(p => Providers.Key(p!.Value) == entry.Field("app").Text()) ?? throw new FormatException();
        if (entry.Field("id").Text() is not { } id || !Id().IsMatch(id) || before.Any(o => o.Source == FromFile + id)) throw new FormatException();
        if (entry.Field("name").Text() is not { } name || !AccountStore.IsName(name)) throw new FormatException();
        CodexLogin? login = null;
        if (entry.Field("login") is { } saved)
        {
            // Never written by OmniGraft.
            if (!isSealed || app != Provider.ChatGpt) throw new FormatException();
            login = CodexLogin.Parse(saved);
        }
        JsonObject? other = null;
        if (entry.Field("signIn") is { } its)
        {
            if (!isSealed || login is not null) throw new FormatException();
            other = SavedLogins.Part(app, its) ?? throw new FormatException();
        }
        var here = all.FirstOrDefault(a => a.Provider == app && CanSave(a) && IdOf(a) == id);
        var there = login is not null && here is not null ? CodexLogin.Saved(here.HomeDir!) : null;
        // It was moved away and comes back: what stayed here stopped working when it was renewed there.
        var older = there is not null && login!.CanFollow(there) ? there : null;
        var isGuess = older is not null && !login!.SurelyFollows(older);
        var user = login?.UserOf(older is null ? all : all.Where(a => a != here), usualHomes);
        var canTake = login is not null && user is null && here is not null && (older is not null || !File.Exists(CodexLogin.FileIn(here.HomeDir!)));
        // One that is there is never replaced, as nobody can tell which of the two still works.
        if (other is not null && here is not null) { if (File.Exists(SavedLogins.PathIn(app, here.HomeDir!))) other = null; else canTake = true; }
        var twice = login is not null && before.Any(o => o.Login?.IsSame(login) == true);
        var kind = twice ? OfferKind.Known : canTake ? OfferKind.Login : here is not null || user is not null ? OfferKind.Known : OfferKind.New;
        var shares = kind == OfferKind.Known ? null : Sharing(login, all.Where(a => a != here), usualHomes);
        var group = kind == OfferKind.New ? AccountStore.Tidy(Plain(entry.Field("group").Text() ?? ""), 40) : null;
        return new()
        {
            App = app, Kind = kind, Here = here, Older = kind == OfferKind.Login ? older : null, IsGuess = kind == OfferKind.Login && isGuess, Source = FromFile + id, Login = kind == OfferKind.Known ? null : login, Other = kind == OfferKind.Known ? null : other, HasLogin = kind != OfferKind.Known && other is not null || login is not null && kind != OfferKind.Known, Email = login?.Email,
            Name = kind == OfferKind.New ? Free(name, app, all, before) : here?.Name ?? name,
            // An account that is here keeps its own.
            Group = group, MoreTags = kind == OfferKind.New ? AccountTags.Join(group, entry.Field("tags").Items().Select(t => Plain(((JsonElement?)t).Text() ?? ""))) : null, Note = kind == OfferKind.New ? AccountStore.Tidy(Plain(entry.Field("note").Text() ?? ""), 200) : null,
            Initials = kind == OfferKind.New ? AccountMarks.Initials(entry.Field("initials").Text()) : null, Colour = kind == OfferKind.New ? AccountMarks.Colour(entry.Field("colour").Text()) : null,
            ReadFrom = app == Provider.Claude ? LimitSource.Known(entry.Field("readFrom").Text()) : null,
            NameFromEmail = entry.Field("nameFromEmail") switch { { ValueKind: JsonValueKind.True } => true, { ValueKind: JsonValueKind.False } => false, _ => null },
            Remark = twice ? Phrase.Of("The same login as another in this file") : kind == OfferKind.Login ? (older is null ? Phrase.Of($"Puts the login back into “{here!.Name}”")
                    : isGuess ? Phrase.Of($"Replaces the login that is in “{here!.Name}”") : Phrase.Of($"Replaces the older copy of this login in “{here!.Name}”"))
                    + (isGuess ? ". " + Phrase.Of("Choose it only if you moved that login to the other PC, as one you signed in with here would be lost") : "") + (shares is null ? "" : $". {shares}")
                : kind == OfferKind.Known && user is null && login is not null ? Phrase.Of($"“{here!.Name}” has a login here already, which is kept")
                : kind == OfferKind.Known ? Phrase.Of($"Already here as “{(here ?? user)!.Name}”") : shares ?? "",
            Suggested = kind != OfferKind.Known && shares is null && !isGuess,
        };
    }

    private static AccountOffer LoginOnly(JsonElement root, string file, IReadOnlyList<Account> all, IReadOnlyList<string> usualHomes)
    {
        if (root.ValueKind == JsonValueKind.Array || root.ValueKind == JsonValueKind.Object && root.Field("tokens") is null && root.Field("auth_mode") is null && root.Field("OPENAI_API_KEY") is null)
            throw new GraftException(Phrase.Of("OmniGraft reads its own files with accounts and the auth.json of Codex. If this is from another tool, export one account there as auth.json."));
        var login = CodexLogin.Parse(root);
        var user = login.UserOf(all, usualHomes);
        var shares = user is null ? Sharing(login, all, usualHomes) : null;
        var whole = Path.GetFileNameWithoutExtension(file);
        var word = whole.Split('@')[0];
        if (word.EndsWith(".auth", StringComparison.OrdinalIgnoreCase)) word = word[..^5];
        if (word.Equals("auth", StringComparison.OrdinalIgnoreCase) || !word.Any(char.IsAsciiLetterOrDigit)) word = "chatgpt";
        return new()
        {
            NameFromEmail = SentNames.TellsEmail(whole, login.Email) || SentNames.TellsEmail(word, login.Email),
            App = Provider.ChatGpt, Kind = user is null ? OfferKind.New : OfferKind.Known, Login = user is null ? login : null, HasLogin = user is null, Email = login.Email,
            Name = user?.Name ?? ClaudeGraft.AccountName(word, all.Where(a => a.Provider == Provider.ChatGpt).Select(a => a.Name)),
            Remark = user is not null ? Phrase.Of($"Already here as “{user.Name}”") : shares ?? "", Suggested = user is null && shares is null,
        };
    }

    /// Signed in apart, both work. A copy that was renewed since looks the same when it is from an older Codex.
    private static string? Sharing(CodexLogin? login, IEnumerable<Account> all, IReadOnlyList<string> usualHomes) => login?.Allowance is { } allowance
        && all.FirstOrDefault(a => a.Provider == Provider.ChatGpt && (a.HomeDir is { } home ? [home] : usualHomes).Any(h => CodexLogin.AllowanceIn(h) == allowance)) is { } same
        ? Phrase.Of($"The same account as “{same.Name}”: they share one allowance, or it is an older copy of that login") : null;

    /// The name as it is, or with a number when it is taken.
    private static string Free(string name, Provider app, IReadOnlyList<Account> all, List<AccountOffer> before)
    {
        var taken = all.Where(a => a.Provider == app).Select(a => a.Name).Concat(before.Where(o => o.App == app && o.Kind == OfferKind.New).Select(o => o.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = name;
        for (var n = 2; taken.Contains(free); n++) free = $"{(name.Length > 36 ? name[..36] : name)}-{n}";
        return free;
    }

    /// Adds all of them or none. Unless the logins are used only here from now on, their limits aren't checked yet, as that can renew one.
    public static IReadOnlyList<Account> Add(AccountStore store, IReadOnlyList<AccountOffer> offers, bool onlyHere) => store.AddAll(offers, onlyHere, Launcher.UsualCodexHomes, IsInUse);

    private static int Number(JsonElement root, string name) => root.Field(name) is { ValueKind: JsonValueKind.Number } it && it.TryGetInt32(out var number) ? number : 0;
}
