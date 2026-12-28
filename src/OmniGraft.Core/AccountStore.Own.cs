namespace OmniGraft.Core;

/// <summary>What is in a data folder that the person made for a second account of Kimi Code or Grok Build. Told by the names in it, as no file of it is opened for this.</summary>
public sealed record PersonsFolder(Provider App, string Folder, int Conversations, bool HasSettings, bool HasSignIn);

/// <summary>Folders that the person made. They are used where they are, and nothing here ever writes, moves or deletes one.</summary>
public sealed partial class AccountStore
{
    /// Where the app notes how settings are kept the same on several PCs.
    public const string SyncNote = "sync.json";
    private static class Synced { public const string On = nameof(On), Folder = nameof(Folder); }

    /// Tests have no stick and no network.
    internal Func<string, DriveType> DriveOf { get; init; } = path => new DriveInfo(path[..1]).DriveType;

    /// What would be used, or why it can't be. Changes nothing.
    public PersonsFolder LookAtFolder(Provider app, string folder) => LookAtFolder(app, folder, Saved());

    /// Uses the folder where it is, as an account.
    public Account UseFolder(Provider app, string name, string folder) => Locked(list =>
    {
        // It can be another one since the person saw what is in it.
        var its = LookAtFolder(app, folder, list);
        var account = new Account
        {
            Provider = app, Name = NameFor(list, app, name), Created = DateTimeOffset.UtcNow, Imported = true, NameFromEmail = false,
            DataDir = its.Folder, HomeDir = its.Folder,
        };
        new LimitHistory(Root).Forget(account);
        list.Add(account);
        return account;
    });

    private PersonsFolder LookAtFolder(Provider app, string folder, IReadOnlyList<Account> list)
    {
        var label = Providers.Label(app);
        if (!AppParts.CanUseFolder(app)) throw new GraftException(Phrase.Of($"A folder that you already have can be used only for Kimi and Grok, not for {label}."));
        folder = Files.Plain(folder.Trim());
        // By the text first, as looking for one elsewhere could start Linux or wait for another computer.
        RefuseDrive(folder);
        if (!Directory.Exists(folder)) throw new GraftException(Phrase.Of("There is no such folder now."));
        folder = Files.Real(folder);
        RefuseDrive(folder);
        RefuseUsed(app, folder, list);
        try { return AppFolders.Look(app, folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"The folder can’t be read. {e.Message}")); }
    }

    /// A drive that goes away takes the sign-in along, and another stick can get its letter.
    private void RefuseDrive(string folder)
    {
        if (!TokenPlaces.HasDrive(folder) || DriveOf(folder) is DriveType.Network) throw new GraftException(Phrase.Of("This folder is on a network or inside Linux. Only one on a drive of this PC can be used."));
        // One without a drive is told right after.
        if (DriveOf(folder) is not (DriveType.Fixed or DriveType.NoRootDirectory)) throw new GraftException(Phrase.Of("This folder is on a drive that can be taken out. Only one on a drive that stays in this PC can be used."));
    }

    private void RefuseUsed(Provider app, string folder, IReadOnlyList<Account> list)
    {
        bool Overlaps(string its) => TokenPlaces.Real(its) is var other && (Files.Same(folder, other) || Files.IsInside(folder, other) || Files.IsInside(other, folder));
        if (Overlaps(Root)) throw new GraftException(Phrase.Of("OmniGraft keeps its own files there, so this folder can’t be used."));
        foreach (var account in list)
        {
            var (whose, called) = (Providers.Label(account.Provider), account.Name);
            var folders = new[] { account.DataDir!, account.HomeDir! };
            if (folders.Any(f => Files.Same(folder, TokenPlaces.Real(f)))) throw new GraftException(Phrase.Of($"This folder is in the list already, as {whose} ({called})."));
            if (folders.Any(Overlaps)) throw new GraftException(Phrase.Of($"This folder is inside or around the one of {whose} ({called}), so the two would mix."));
        }
        var label = Providers.Label(app);
        if (Usual(app).Homes.Append(KimiGrok.FolderOf(app, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))).Any(f => Files.Same(folder, TokenPlaces.Real(f))))
            throw new GraftException(Phrase.Of($"This is the folder that {label} uses by itself. OmniGraft has it already, as the account “default”."));
        if (AppParts.HomeVariable(app) is { } name && Enum.GetValues<EnvironmentVariableTarget>().Any(from => Variable(name, from) is { Length: > 0 } its && Path.IsPathFullyQualified(its) && Files.Same(folder, TokenPlaces.Real(its))))
            throw new GraftException(Phrase.Of($"The variable {name} of Windows leads to this folder, so {label} uses it by itself. Take the variable away first."));
        foreach (var other in Enum.GetValues<Provider>())
            if (Usual(other) is var usual && usual.Data.Concat(usual.Homes).Any(Overlaps)) { var its = Providers.Label(other); throw new GraftException(Phrase.Of($"This folder is inside or around the one that {its} uses by itself, so the two would mix.")); }
        // The settings that are kept the same on several PCs are written there.
        if (JsonFields.ReadFile(Path.Combine(Root, SyncNote)) is { ValueKind: System.Text.Json.JsonValueKind.Object } sync && sync.Field(Synced.On) is { ValueKind: System.Text.Json.JsonValueKind.True } && sync.Field(Synced.Folder).Text() is { Length: > 0 } shared && Path.IsPathFullyQualified(shared) && Overlaps(shared) && !Files.IsInside(folder, TokenPlaces.Real(shared)))
            throw new GraftException(Phrase.Of("OmniGraft keeps your settings for several PCs in this folder, so it can’t be used for an account."));
    }

    /// The app uses it by itself by now, such as when its variable was set, and it would show and count twice.
    private bool IsUsualByNow(Account account) => account.IsPersonsFolder && Usual(account.Provider).Homes.Any(f => Files.Same(TokenPlaces.Real(f), account.HomeDir!));

    /// Why an account of this name is saved and can't be found, or null.
    private GraftException? UsedByItself(IEnumerable<Account> list, Provider app, string name)
    {
        if (list.FirstOrDefault(a => a.Provider == app && Named(a, name.Trim())) is not { } its || !IsUsualByNow(its)) return null;
        var (label, variable, called) = (Providers.Label(app), AppParts.HomeVariable(app)!, its.Name);
        return new(Phrase.Of($"“{called}” is in the folder that {label} uses by itself now, because the variable {variable} leads there. So it shows as “default”. Take the variable away to see “{called}” again."));
    }

    private string NameFor(List<Account> list, Provider app, string name) => UsedByItself(list, app, name) is { } why ? throw why : CheckName(list, app, name);
}

/// <summary>Tells the data folder of one app from that of another by the names in it. From the makers' source and documentation: github.com/MoonshotAI/kimi-code and github.com/xai-org/grok-build, seen on 28 December 2026.</summary>
internal static class AppFolders
{
    public static PersonsFolder Look(Provider app, string folder)
    {
        bool Has(params string[] parts) => Path.Combine([folder, .. parts]) is var its && (File.Exists(its) || Directory.Exists(its));
        var conversations = new Dictionary<Provider, int> { [Provider.Kimi] = Sessions(folder, "state.json"), [Provider.Grok] = Sessions(folder, "summary.json") };
        var hasKimi = conversations[Provider.Kimi] > 0 || Has("session_index.jsonl") || Has("tui.toml") || Has("logs", "kimi-code.log");
        var hasGrok = conversations[Provider.Grok] > 0 || Has("pager.toml") || Has("agent_id") || Has("logs", "unified.jsonl");
        // The older command has a sign-in of the same name.
        var isOlder = !hasKimi && Has("kimi.json");
        var hasSignIn = app == Provider.Grok ? Has("auth.json")
            : Directory.Exists(Path.Combine(folder, "credentials")) && Directory.EnumerateFiles(Path.Combine(folder, "credentials"), "kimi-code*.json").Any();
        hasKimi |= !isOlder && app == Provider.Kimi && hasSignIn;
        if (app == Provider.Kimi ? hasKimi : hasGrok) return new(app, folder, conversations[app], Has("config.toml"), hasSignIn);

        var label = Providers.Label(app);
        if (isOlder) throw new GraftException(Phrase.Of("This is a folder of the older Kimi CLI, which OmniGraft doesn’t know. Only one of Kimi Code can be used."));
        if (hasKimi || hasGrok)
        {
            var other = Providers.Label(hasKimi ? Provider.Kimi : Provider.Grok);
            throw new GraftException(Phrase.Of($"This is a folder of {other}, not of {label}. Choose {other} as the app first."));
        }
        if (Has("user-settings.json") && app == Provider.Grok) throw new GraftException(Phrase.Of("This is a folder of another program called grok. Only one of Grok Build, from xAI, can be used."));
        if (Has("auth.json") || Has(".credentials.json")) throw new GraftException(Phrase.Of($"This looks like a folder of Codex or Claude Code, not of {label}."));
        var variable = AppParts.HomeVariable(app)!;
        throw new GraftException(Phrase.Of($"Nothing of {label} was found there. Choose the folder itself that {variable} led to, with “sessions” in it."));
    }

    private static int Sessions(string folder, string about)
    {
        var root = Path.Combine(folder, "sessions");
        return !Directory.Exists(root) || Files.IsLink(root) ? 0 : ChatSessions.Below(new(root)).SelectMany(ChatSessions.Below).Count(f => File.Exists(Path.Combine(f.FullName, about)));
    }
}
