using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The saved accounts, in accounts.json under the OmniGraft folder.</summary>
public sealed class AccountStore(string root)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultRoot =>
        Environment.GetEnvironmentVariable("OMNIGRAFT_HOME") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".omnigraft");

    public string Root { get; } = Files.Full(root);
    private string ListFile => Path.Combine(Root, "accounts.json");
    private string Profiles => Path.Combine(Root, "profiles");

    public IReadOnlyList<Account> Saved()
    {
        if (!File.Exists(ListFile)) return [];
        try
        {
            var list = JsonSerializer.Deserialize<List<Account>>(File.ReadAllText(ListFile), Json);
            if (list is null || list.Any(a => a?.DataDir is null || a.HomeDir is null || string.IsNullOrEmpty(a.Name)))
                throw new JsonException();
            return list;
        }
        catch (JsonException)
        {
            throw new GraftException($"{ListFile} can't be read, so nothing was changed. Fix it or move it aside.");
        }
    }

    /// Every account, with each app's own default first.
    public IReadOnlyList<Account> All()
    {
        var saved = Saved();
        return Enum.GetValues<Provider>()
            .SelectMany(p => saved.Where(a => a.Provider == p).Prepend(Account.Default(p))).ToList();
    }

    public Account Find(Provider provider, string name) =>
        All().FirstOrDefault(a => a.Provider == provider && Named(a, name))
        ?? throw new GraftException($"No {Providers.Label(provider)} account called '{name}'. Run 'omnigraft list' to see them.");

    public Account Add(Provider provider, string name) => Locked(list =>
    {
        name = CheckName(list, provider, name);
        // A folder left from a removed account still holds its login.
        var folder = Path.Combine(Profiles, Providers.Key(provider), name);
        for (var n = 2; Path.Exists(folder); n++)
            folder = Path.Combine(Profiles, Providers.Key(provider), $"{name}-{n}");
        var account = new Account
        {
            Provider = provider, Name = name, Created = DateTimeOffset.UtcNow,
            DataDir = Path.Combine(folder, "data"), HomeDir = Path.Combine(folder, "home"),
        };
        Directory.CreateDirectory(account.DataDir);
        Directory.CreateDirectory(account.HomeDir);
        list.Add(account);
        return account;
    });

    /// Uses another tool's data folder where it is.
    public Account Import(Provider provider, string name, string dataDir) => Locked(list =>
    {
        if (list.Any(a => Files.Same(a.DataDir!, dataDir)))
            throw new GraftException($"{dataDir} is already in the list.");
        name = CheckName(list, provider, name);
        var account = new Account
        {
            Provider = provider, Name = name, Created = DateTimeOffset.UtcNow, Imported = true,
            DataDir = Files.Full(dataDir),
            HomeDir = Path.Combine(Profiles, Providers.Key(provider), name + "-" + Guid.NewGuid().ToString("N")[..6], "home"),
        };
        Directory.CreateDirectory(account.HomeDir);
        list.Add(account);
        return account;
    });

    public Account Rename(Provider provider, string from, string to) => Locked(list =>
    {
        var index = IndexOf(list, provider, from);
        var old = list[index];
        list.RemoveAt(index);
        var renamed = old with { Name = CheckName(list, provider, to) };
        list.Insert(index, renamed);
        return renamed;
    });

    /// Forgets an account. Its files stay unless deleteData, and a folder from
    /// another tool always stays.
    public Account Remove(Provider provider, string name, bool deleteData) => Locked(list =>
    {
        var index = IndexOf(list, provider, name);
        var account = list[index];
        if (deleteData)
        {
            foreach (var folder in new[] { account.Imported ? null : account.DataDir, account.HomeDir })
            {
                if (folder is null) continue;
                if (!Files.IsInside(folder, Profiles))
                    throw new GraftException($"{folder} is outside OmniGraft's folder, so it was not deleted.");
                Files.DeleteTree(folder);
            }
            var parent = Path.GetDirectoryName(account.HomeDir!)!;
            if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
        }
        list.RemoveAt(index);
        return account;
    });

    private static bool Named(Account a, string name) => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static int IndexOf(List<Account> list, Provider provider, string name)
    {
        if (name.Equals(Account.DefaultName, StringComparison.OrdinalIgnoreCase))
            throw new GraftException("The default account belongs to the app itself and can't be changed here.");
        var index = list.FindIndex(a => a.Provider == provider && Named(a, name));
        return index >= 0 ? index : throw new GraftException($"No {Providers.Label(provider)} account called '{name}'.");
    }

    private static string CheckName(List<Account> list, Provider provider, string name)
    {
        name = name.Trim();
        // The name becomes a folder and a command-line word.
        if (name.Length is 0 or > 40 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || name[0] == '-')
            throw new GraftException("Use 1 to 40 letters, digits, '-' or '_' for a name, not starting with '-'.");
        if (IsReserved(name)) throw new GraftException($"'{name}' is reserved. Choose another name.");
        if (list.Any(a => a.Provider == provider && Named(a, name)))
            throw new GraftException($"There is already a {Providers.Label(provider)} account called '{name}'.");
        return name;
    }

    private static bool IsReserved(string name)
    {
        var n = name.ToLowerInvariant();
        return n is Account.DefaultName or "con" or "prn" or "aux" or "nul"
            || (n.Length == 4 && (n.StartsWith("com") || n.StartsWith("lpt")) && char.IsAsciiDigit(n[3]));
    }

    private T Locked<T>(Func<List<Account>, T> change)
    {
        Directory.CreateDirectory(Root);
        FileStream? gate = null;
        for (var attempt = 0; gate is null; attempt++)
        {
            try { gate = new FileStream(Path.Combine(Root, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 50) { Thread.Sleep(100); }
            catch (IOException) { throw new GraftException("Another OmniGraft is busy. Try again in a moment."); }
        }
        using (gate)
        {
            var list = Saved().ToList();
            var result = change(list);
            Files.WriteAtomic(ListFile, JsonSerializer.Serialize(list, Json));
            return result;
        }
    }
}
