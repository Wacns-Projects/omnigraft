using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

[Flags] public enum SetupParts { None = 0, Instructions = 1, Skills = 2, Extensions = 4, Settings = 8 }

/// <summary>An added account can use the instructions, skills, extensions and settings of another one of its app. It gets copies, anew before each opening when they changed there, and what it had
/// before is kept and comes back. Nothing is ever written to the account it comes from. Keys, sign-ins, hooks and how much an agent may do without asking stay each account's own.</summary>
public sealed partial class SetupShare(string root, Func<Account, string?>? why = null)
{
    public const string FileName = "shared-setup.json", FolderName = "setup-before";
    private const long Largest = 200 << 20;
    private const int Most = 20_000;

    /// Home tells the account that gets it, and From the one it comes from: "" for the app's own.
    private sealed record Entry(Provider App, string Home, string From, SetupParts Parts);
    /// Instead of a folder that another account could get later.
    private const string Gone = "?";
    private enum Kind { File, Folder, Json, Keys }
    private sealed record Item(SetupParts Part, bool IsData, string Name, Kind Kind, string[]? Keys = null);

    private static Item File(SetupParts part, string name) => new(part, false, name, Kind.File);
    private static Item Folder(SetupParts part, string name) => new(part, false, name, Kind.Folder);

    /// ChatGPT has its settings in one file with the folders it trusts, which OmniGraft never writes.
    private static readonly Dictionary<Provider, Item[]> Items = new()
    {
        [Provider.Claude] =
        [
            File(SetupParts.Instructions, "CLAUDE.md"), Folder(SetupParts.Instructions, "rules"),
            Folder(SetupParts.Skills, "skills"), Folder(SetupParts.Skills, "commands"), Folder(SetupParts.Skills, "agents"), Folder(SetupParts.Skills, "output-styles"),
            new(SetupParts.Extensions, false, ".claude.json", Kind.Keys, ["mcpServers"]), new(SetupParts.Extensions, true, "claude_desktop_config.json", Kind.Keys, ["mcpServers"]),
            new(SetupParts.Settings, false, "settings.json", Kind.Json), File(SetupParts.Settings, "keybindings.json"), new(SetupParts.Settings, false, ".claude.json", Kind.Keys, ["theme"]),
        ],
        [Provider.ChatGpt] = [File(SetupParts.Instructions, "AGENTS.md"), Folder(SetupParts.Skills, "skills"), Folder(SetupParts.Skills, "prompts"), Folder(SetupParts.Skills, "agents")],
        [Provider.Kimi] = [File(SetupParts.Instructions, "AGENTS.md"), Folder(SetupParts.Skills, "skills"), Folder(SetupParts.Skills, "agents"), new(SetupParts.Extensions, false, "mcp.json", Kind.Keys, ["mcpServers"])],
        [Provider.Grok] = [File(SetupParts.Instructions, "AGENTS.md"), Folder(SetupParts.Skills, "skills"), Folder(SetupParts.Skills, "commands"), Folder(SetupParts.Skills, "agents")],
        [Provider.Antigravity] =
        [
            File(SetupParts.Instructions, @".gemini\GEMINI.md"), File(SetupParts.Instructions, @".gemini\AGENTS.md"), Folder(SetupParts.Skills, @".gemini\skills"), Folder(SetupParts.Extensions, @".gemini\extensions"),
            // Where the app and its command both look since they share a folder.
            Folder(SetupParts.Skills, @".gemini\config\skills"), Folder(SetupParts.Skills, @".gemini\config\agents"), new(SetupParts.Extensions, false, @".gemini\config\mcp_config.json", Kind.Keys, ["mcpServers"]),
            new(SetupParts.Settings, true, @"User\settings.json", Kind.Json), new(SetupParts.Settings, true, @"User\keybindings.json", Kind.File),
            new(SetupParts.Settings, false, @".antigravity\argv.json", Kind.Keys, ["locale"]), new(SetupParts.Settings, false, @".gemini\antigravity-cli\settings.json", Kind.Json),
        ],
    };

    /// Stays with each account: keys and commands that hand one out, our own entries, and whatever loosens the questions an agent asks.
    [GeneratedRegex(@"^(env|hooks|statusLine|apiKeyHelper|proxyAuthHelper|awsAuthRefresh|awsCredentialExport|gcpAuthRefresh|otelHeadersHelper|forceLogin\w*)$|token|secret|password|api.?key|bypass|dangerous|auto.?(approve|execut|run)|sandbox|permission|toolPermission|trust", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Own();

    public static bool CanUse(Account account) => account is { LimitsOnly: false, IsPlace: false, IsExport: false };
    /// Nothing is written into a folder that the person made.
    public static bool CanGet(Account account) => CanUse(account) && account is { IsDefault: false, IsPersonsFolder: false, Imported: false };
    public static SetupParts PartsOf(Provider app) => Items[app].Aggregate(SetupParts.None, (a, i) => a | i.Part);

    private static string KeyOf(Account account) => account.IsDefault ? "" : Files.Full(TokenRecords.Home(account));
    private string Place => Path.Combine(root, FileName);
    private string BeforeOf(Account account) => Path.Combine(root, FolderName, TokenRecords.Hash($"{account.Provider}|{KeyOf(account).ToUpperInvariant()}").ToString("x16"));

    private List<Entry> Load()
    {
        try { return Files.ReadIfThere(Place) is { } text ? JsonSerializer.Deserialize<List<Entry>>(text) ?? [] : []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"{Place} can’t be read, so nothing was changed.")); }
    }
    private void Save(List<Entry> all) => Files.WriteAtomic(Place, JsonSerializer.Serialize(all));
    private static bool Is(Entry entry, Account account) => entry.App == account.Provider && entry.Home.Equals(KeyOf(account), StringComparison.OrdinalIgnoreCase);

    /// Without a From when that account isn't in the list any more. Then it keeps what it got last until it is given its own back.
    public (Account? From, SetupParts Parts)? Of(Account account, IReadOnlyList<Account> accounts) =>
        CanGet(account) && System.IO.File.Exists(Place) && Load().FirstOrDefault(e => Is(e, account)) is { } its ? (accounts.FirstOrDefault(a => a.Provider == its.App && KeyOf(a).Equals(its.From, StringComparison.OrdinalIgnoreCase)), its.Parts) : null;

    /// From now on it uses these parts of the other. Those it had chosen before and hasn't now come back as they were.
    public void Follow(Account account, Account from, SetupParts parts, IReadOnlyList<Account> accounts)
    {
        parts &= PartsOf(account.Provider);
        if (!CanGet(account) || !CanUse(from) || from.Provider != account.Provider || KeyOf(from) == KeyOf(account) || parts == SetupParts.None) throw new GraftException(Phrase.Of("This account can’t use the setup of that one."));
        for (var at = from; Of(at, accounts) is { From: { } next }; at = next)
            if (KeyOf(next) == KeyOf(account)) throw new GraftException(Phrase.Of($"“{from.Name}” uses the setup of “{account.Name}” already."));
        RefuseIfInUse(account);
        var all = Load();
        if (all.FirstOrDefault(e => Is(e, account)) is { } was) PutBack(account, was.Parts & ~parts);
        all.RemoveAll(e => Is(e, account));
        all.Add(new(account.Provider, KeyOf(account), KeyOf(from), parts));
        Save(all);
        Bring(account, from, parts);
    }

    /// Its own setup comes back.
    public void Stop(Account account)
    {
        RefuseIfInUse(account);
        GiveBack(account);
    }

    private void GiveBack(Account account)
    {
        var all = Load();
        if (all.FirstOrDefault(e => Is(e, account)) is not { } its) return;
        PutBack(account, its.Parts);
        all.Remove(its);
        Save(all);
        if (Directory.Exists(BeforeOf(account))) Files.DeleteTree(BeforeOf(account));
    }

    private void RefuseIfInUse(Account account) { if ((why ?? WhyInUse)(account) is { } its) throw new GraftException(its); }
    internal static string? WhyInUse(Account account) => AccountStore.IsOpen(account) || Running.Find(account) is not null ? Phrase.Of("It is open. Quit it first.") : new RunningCommands.OneLook().Why(account.HomeDir!);

    /// Nothing of it keeps an account closed.
    internal static void BeforeOpening(AccountStore store, Account account)
    {
        if (!System.IO.File.Exists(Path.Combine(store.Root, FileName))) return;
        try
        {
            var share = new SetupShare(store.Root);
            if (share.Of(account, store.All()) is { From: { } from } its && WhyInUse(account) is null) share.Bring(account, from, its.Parts);
        }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private static string? PathOf(Account account, Item item)
    {
        if (item.IsData) return (account.DataDir ?? (account.Provider == Provider.Claude ? Usage.DefaultClaudeData() : account.Provider == Provider.Antigravity ? Path.Combine(Apps.Roaming, "Antigravity") : null)) is { } data ? Path.Combine(data, item.Name) : null;
        // The home of Antigravity is the whole home folder.
        if (account.Provider == Provider.Antigravity) return Path.Combine(account.HomeDir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), item.Name);
        var home = account.HomeDir ?? TokenRecords.Home(account);
        // Beside its usual folder and not in it.
        return item.Name == ".claude.json" && account.IsDefault && !System.IO.File.Exists(Path.Combine(home, item.Name)) ? Path.Combine(Path.GetDirectoryName(home)!, item.Name) : Path.Combine(home, item.Name);
    }

    private void Bring(Account account, Account from, SetupParts parts)
    {
        foreach (var item in Items[account.Provider].Where(i => parts.HasFlag(i.Part)))
        {
            if (PathOf(from, item) is not { } source || PathOf(account, item) is not { } target) continue;
            var isNew = false;
            try
            {
                isNew = KeepBefore(account, item, target);
                if (item.Kind == Kind.Folder) CopyFolder(source, target);
                else if (item.Kind == Kind.File) CopyFile(source, target);
                else CopyJson(source, target, item);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Nothing came, so nothing of its own should be away.
                if (isNew) try { PutBack(account, item); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
                throw new GraftException(Phrase.Of($"{Path.GetFileName(target)} couldn’t be copied. {e.Message}"));
            }
        }
    }

    /// Once, as it was before the other's came. An empty mark says that there was none. A folder goes there whole, with what isn't shared, such as the history of Git.
    private bool KeepBefore(Account account, Item item, string target)
    {
        var kept = KeptOf(account, item);
        if (Path.Exists(kept) || Path.Exists(kept + ".none")) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        if (!Path.Exists(target) && !Files.IsLink(target)) System.IO.File.WriteAllText(kept + ".none", "");
        else if (item.Kind == Kind.Folder) MoveWhole(target, kept);
        else System.IO.File.Copy(target, kept);
        return true;
    }

    /// Also to another drive, as the files of an account can be on one.
    private static void MoveWhole(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        string DriveOf(string file) => Path.GetPathRoot(Files.Real(Path.GetDirectoryName(file)!))!;
        if (Files.IsLink(from) || DriveOf(from).Equals(DriveOf(to), StringComparison.OrdinalIgnoreCase))
        {
            if (!Files.IsLink(from)) { Files.Move(from, to); return; }
            Files.CreateJunction(to, Files.Real(from));
            Directory.Delete(from);
            return;
        }
        var next = to + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { AccountPlace.Copy(new(from), next, default); Files.Move(next, to); }
        finally { if (Directory.Exists(next)) Files.DeleteTree(next); }
        Files.DeleteTree(from);
    }
    private string KeptOf(Account account, Item item) => Path.Combine(BeforeOf(account), $"{(int)item.Part}-{(item.IsData ? "data" : "home")}", item.Name);

    private void PutBack(Account account, SetupParts parts)
    {
        foreach (var item in Items[account.Provider].Where(i => parts.HasFlag(i.Part))) PutBack(account, item);
    }

    private void PutBack(Account account, Item item)
    {
        var kept = KeptOf(account, item);
        if (PathOf(account, item) is not { } target || !Path.Exists(kept) && !Files.IsLink(kept) && !Path.Exists(kept + ".none")) return;
        if (item.Kind == Kind.Folder)
        {
            if (Directory.Exists(target)) Files.DeleteTree(target);
            if (!Path.Exists(kept + ".none")) MoveWhole(kept, target);
        }
        else
        {
            if (item.Kind == Kind.File) CopyFile(kept, target); else CopyJson(kept, target, item);
            System.IO.File.Delete(kept);
        }
        System.IO.File.Delete(kept + ".none");
    }

    private static void CopyFile(string source, string target)
    {
        if (!System.IO.File.Exists(source)) { if (System.IO.File.Exists(target)) System.IO.File.Delete(target); return; }
        var bytes = System.IO.File.ReadAllBytes(source);
        if (System.IO.File.Exists(target) && System.IO.File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Files.WriteAtomic(target, bytes);
    }

    /// Only what is another one. One that can't be read as JSON, such as one with remarks, is left alone.
    private static void CopyJson(string source, string target, Item item)
    {
        var from = Read(source);
        if (from is null && System.IO.File.Exists(source)) return;
        var to = Read(target);
        if (to is null && System.IO.File.Exists(target)) return;
        if ((from ?? to) is null) return;
        var next = new JsonObject();
        bool Shares(string key) => item.Keys?.Contains(key) ?? !Own().IsMatch(key);
        foreach (var (key, value) in to ?? []) if (!Shares(key)) next[key] = value?.DeepClone();
        foreach (var (key, value) in from ?? []) if (Shares(key)) next[key] = value?.DeepClone();
        if (JsonNode.DeepEquals(next, to ?? [])) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Files.WriteAtomic(target, Encoding.UTF8.GetBytes(next.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));

        static JsonObject? Read(string file)
        {
            try { return Files.ReadIfThere(file) is { } text ? JsonNode.Parse(text) as JsonObject : null; }
            catch (Exception e) when (e is JsonException or ArgumentException) { return null; }
        }
    }

    /// The whole of it is made beside the old one, and then takes its place.
    /// <param name="whole">Also what a setup leaves out, as a skill can need it.</param>
    internal static void CopyFolder(string source, string target, bool whole = false)
    {
        var files = new List<(string From, string Name)>();
        var bytes = 0L;
        if (Directory.Exists(source)) List(source, "", 0);
        if (Directory.Exists(target) && !Files.IsLink(target) && IsSame()) return;
        var next = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            foreach (var (from, name) in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(next, name))!);
                System.IO.File.Copy(from, Path.Combine(next, name));
            }
            // Codex makes some of its own there, and they aren't anybody's.
            if (Directory.Exists(target) && files.Count > 0)
                foreach (var own in new DirectoryInfo(target).EnumerateDirectories().Where(d => !IsShared(d.Name)).ToList()) Files.Move(own.FullName, Path.Combine(next, own.Name));
            if (Directory.Exists(target)) Files.DeleteTree(target);
            if (Directory.Exists(next)) Files.Move(next, target);
        }
        finally { if (Directory.Exists(next)) Files.DeleteTree(next); }

        // Links are followed, as skills are often links. What Codex brings itself begins with a dot.
        void List(string folder, string inside, int depth)
        {
            if (depth > 12) throw new IOException(Phrase.Of("Its folders are too deep, or a link leads back into itself."));
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                files.Add((file.FullName, Path.Combine(inside, file.Name)));
                if ((bytes += file.Length) > Largest || files.Count > Most) throw new IOException(Phrase.Of("There is too much in this folder."));
            }
            foreach (var name in new DirectoryInfo(folder).EnumerateDirectories().Select(d => d.Name).Where(n => whole ? n != ".git" : IsShared(n))) List(Path.Combine(folder, name), Path.Combine(inside, name), depth + 1);
        }
        static bool IsShared(string name) => !name.StartsWith('.') && name is not "node_modules";
        bool IsSame()
        {
            var there = Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(target, f)).Where(f => IsShared(f.Split('\\')[0]) || !f.Contains('\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return there.Count == files.Count && files.All(f => there.Contains(f.Name) && new FileInfo(f.From) is var a && new FileInfo(Path.Combine(target, f.Name)) is var b && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc);
        }
    }

    /// It leaves the list. Where its files stay, its own setup goes back to them first. Whoever used its setup keeps what it got, and can still have its own back.
    internal void Forget(Account account)
    {
        try
        {
            if (!System.IO.File.Exists(Place)) return;
            if (Directory.Exists(account.HomeDir)) GiveBack(account);
            var all = Load();
            var next = all.Where(e => !Is(e, account)).Select(e => e.App == account.Provider && e.From.Equals(KeyOf(account), StringComparison.OrdinalIgnoreCase) ? e with { From = Gone } : e).ToList();
            if (!next.SequenceEqual(all)) Save(next);
            if (Directory.Exists(BeforeOf(account))) Files.DeleteTree(BeforeOf(account));
        }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
    }
}
