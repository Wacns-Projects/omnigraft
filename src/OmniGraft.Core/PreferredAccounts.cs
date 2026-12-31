using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>The account of each app that is used when nobody names one and no project folder decides, in preferred.json. Without a choice it is asked for a name.</summary>
public sealed class PreferredAccounts(AccountStore store)
{
    public const string FileName = "preferred.json";
    private sealed record Entry(string App, string Account, DateTimeOffset Created, string Name);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private string Place => Path.Combine(store.Root, FileName);

    private List<Entry> Read()
    {
        try { return Files.ReadIfThere(Place) is { } text ? [.. (JsonSerializer.Deserialize<List<Entry?>>(text) ?? []).OfType<Entry>().Where(e => e is { App: not null, Account: not null, Name: not null })] : []; }
        // Never as if none was chosen, or another account could be used without a word.
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read. It says which account you prefer, so fix it or move it aside."));
        }
    }

    public bool Is(Account account) => Read().Any(e => Fits(e, account));
    private static bool Fits(Entry entry, Account account) => AccountKey.Fits(account, entry.App, entry.Account, entry.Created);

    /// Null when none was chosen. One that is gone is said, and never replaced by another.
    public Account? Of(Provider app)
    {
        if (Read().FirstOrDefault(e => e.App == Providers.Key(app)) is not { } its) return null;
        return store.All().FirstOrDefault(a => Fits(its, a)) ?? throw new GraftException($"The {Providers.Label(app)} account '{its.Name}' that you prefer isn't in the list any more. Nothing was started. Choose another with 'omnigraft prefer {Providers.Key(app)} <name>'.");
    }

    public void Choose(Account account) => store.Alone(() =>
    {
        account.RefuseIfOnlyRead();
        if (!store.IsListed(account)) throw new GraftException(Phrase.Of("This account was removed meanwhile, so nothing was changed."));
        Write([.. Read().Where(e => e.App != Providers.Key(account.Provider)), new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, account.Name)]);
        return true;
    });

    /// Says whether there was one.
    public bool Clear(Provider app) => store.Alone(() =>
    {
        var all = Read();
        if (all.RemoveAll(e => e.App == Providers.Key(app)) == 0) return false;
        Write(all);
        return true;
    });

    private void Write(List<Entry> all) { if (all.Count > 0) Files.WriteAtomic(Place, JsonSerializer.Serialize(all, Json)); else File.Delete(Place); }

    /// By the store, which has its turn already.
    internal void Renamed(Account account, string? was = null)
    {
        var before = was is null ? account : account with { DataDir = was };
        try
        {
            var all = Read();
            if (all.Any(e => Fits(e, before))) Write([.. all.Select(e => Fits(e, before) ? e with { Name = account.Name, Account = account.DataDir ?? "" } : e)]);
        }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
    }
}
