using OmniGraft.Core;

/// <summary>Which API service the command of each account uses. The keys are added in the window, as one typed here would stay in the history of the terminal.</summary>
internal static class ServiceCommands
{
    public const string Usage = "omnigraft service [--json], omnigraft service <app> <name> <service>, or omnigraft service <app> <name> --off", WithUsage = "omnigraft with <service> <app> [<name>] [--] [args...]";
    private const string None = "There is no API service yet. Add one in the OmniGraft window, in Settings under API services.";

    public static IEnumerable<string> Choose(AccountStore store, ApiServices services, Input input)
    {
        if (input.Words.Length != (input.Has("--off") ? 2 : 3) || input.Has("--json")) throw new UsageError($"Usage: {Usage}");
        Provider app;
        try { app = Providers.Parse(input.Words[0]); }
        catch (GraftException e) { throw new UsageError(e.Message); }
        var account = store.Find(app, input.Words[1]);
        var title = $"{Providers.Label(account.Provider)} ({account.Name})";
        if (input.Has("--off"))
        {
            services.Use(account, null);
            return [$"The command of {title} uses its own sign-in."];
        }
        var its = services.Load() is { Services.Count: > 0 } book ? book.Named(input.Words[2]) ?? throw new GraftException($"There is no service called {input.Words[2]}. Show them with: omnigraft service") : throw new GraftException(None);
        services.Use(account, its.Id);
        return [$"The command of {title} uses {its.Name} from its next start on. {its.Name} is paid by itself, not with your subscription.", $"Back to its own sign-in: omnigraft service {input.Words[0]} {account.Name} --off"];
    }

    public static IEnumerable<string> List(AccountStore store, ServiceBook book)
    {
        if (book.Services.Count == 0) return [None];
        var all = store.All();
        return book.Services.Select(s =>
        {
            var users = all.Where(a => book.IdOf(a) == s.Id).Select(a => $"{Providers.Label(a.Provider)} ({a.Name})").ToList();
            var apps = Enum.GetValues<Provider>().Where(s.Fits).Select(Providers.Label);
            return $"{s.Name}, for {string.Join(", ", apps)}. {(users.Count == 0 ? "No account uses it" : $"Used by {string.Join(", ", users)}")}";
        });
    }

    /// Never the key, nor whether a header is set and which.
    public static object Listed(AccountStore store, ServiceBook book)
    {
        var all = store.All();
        return book.Services.Select(s => new
        {
            id = s.Id, name = s.Name, apps = Enum.GetValues<Provider>().Where(s.Fits).Select(Providers.Key).ToList(), hasKey = s.HasSecret,
            usedBy = all.Where(a => book.IdOf(a) == s.Id).Select(a => new { app = Providers.Key(a.Provider), name = a.Name }).ToList(),
        }).ToList();
    }
}
