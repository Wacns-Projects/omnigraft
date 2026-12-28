using System.Net;
using System.Text.Json;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>The order is that on screen.</summary>
public enum HealthLevel { NeedsYou, WorthKnowing, Fine }

/// <summary>Where a step leads. None of them repairs anything by itself. ByHand is for one that no button can lead to.</summary>
public enum HealthPlace { ByHand, Commands, Storage, OwnFolder, File, Variables, AllVariables, Network, Proxy, Clock, StartupApps, Internet }

/// <summary>The one next step of a finding. Button is what the window calls it. Tell says the same to somebody who reads it in a terminal.</summary>
public sealed record HealthStep(HealthPlace Place, string Button, string Tell)
{
    /// What the window says beside the button, when the place it opens doesn't make it clear, or in place of a button.
    public string Beside { get; init; } = "";
}

/// <summary>What one check found, in the same words for the window and for `omnigraft doctor`. Names of accounts aren't in the texts, as they can be hidden. File is for the step, and never shown in the window.</summary>
public sealed record HealthFinding(HealthLevel Level, string Title, string Meaning = "", HealthStep? Step = null)
{
    public IReadOnlyList<Account> Accounts { get; init; } = [];
    public string? File { get; init; }
}

/// <summary>Findings are sorted, the most important first. Done is less than Total only when it was stopped.</summary>
public sealed record HealthResult(IReadOnlyList<HealthFinding> Findings, int Done, int Total)
{
    public bool WasStopped => Done < Total;
    public IReadOnlyList<HealthFinding> Of(HealthLevel level) => Findings.Where(f => f.Level == level).ToList();
}

public enum KeyScope { Process, User, Machine }

/// <summary>What the checks look at. Each one can be replaced, so that a test never sees this PC.</summary>
public sealed record HealthSources
{
    public required Func<Provider, AppCheck> App { get; init; }
    /// OmniGraft's folder.
    public required Func<string> Root { get; init; }
    /// The accounts in the list, and those with the ones that each app has by itself.
    public required Func<IReadOnlyList<Account>> Added { get; init; }
    public required Func<IReadOnlyList<Account>> All { get; init; }
    /// Names only: a value can be secret, so it isn't even asked for.
    public required Func<IReadOnlyList<(KeyScope Scope, string Name)>> Variables { get; init; }
    public required Func<string, long, bool> HasRoom { get; init; }
    public required Func<Uri, CancellationToken, Task<HttpResponseMessage>> Ask { get; init; }
    public required Func<Uri, bool> UsesProxy { get; init; }
    /// What the person chose about the internet in OmniGraft.
    public Func<InternetChoice> Choice { get; init; } = () => new();
    public required Func<DateTimeOffset> Now { get; init; }
    public required Func<bool> StartIsBlocked { get; init; }
    /// The settings of Claude Code that an organisation can put on this PC: the files, which needn't be there, and the texts out of the registry.
    public required Func<(IReadOnlyList<string> Files, IReadOnlyList<string> Texts)> OfOrganisation { get; init; }
    /// How long a check may take. After that the others don't wait for it any more.
    public TimeSpan AtMost { get; init; } = TimeSpan.FromSeconds(15);

    /// No cookies, no sign-in, and no way to another address than the one that is asked.
    private static readonly HttpClient Web = new(Internet.Handler(InternetUse.Check, connect: TimeSpan.FromSeconds(8))) { Timeout = TimeSpan.FromSeconds(10) };

    public static HealthSources OfThisPc(Func<AccountStore> store, Func<Provider, AppCheck>? app = null) => new()
    {
        App = app ?? Checkup.AppNow, Root = () => store().Root, Added = () => store().Saved(), All = () => store().All(), Variables = SavedKeys.Now, HasRoom = Files.HasRoom, Now = () => DateTimeOffset.UtcNow, StartIsBlocked = StartupApproval.BlocksNow, OfOrganisation = ManagedSettings.Now,
        Choice = () => Internet.Choice(), UsesProxy = to => HttpClient.DefaultProxy.GetProxy(to) is { } by && by != to,
        Ask = async (address, cancel) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Add("User-Agent", "OmniGraft");
            return await Web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        },
    };
}

/// <summary>Environment variables that can stand in for the sign-in of an account, or choose where its requests go.</summary>
public static class SavedKeys
{
    internal const string Address = "ANTHROPIC_BASE_URL", Headers = "ANTHROPIC_CUSTOM_HEADERS";
    internal const string Token = "ANTHROPIC_AUTH_TOKEN", Key = "ANTHROPIC_API_KEY", Profile = "ANTHROPIC_PROFILE", ForRuns = "CODEX_API_KEY", ForCodex = "CODEX_ACCESS_TOKEN";
    /// Each one has Claude Code use another provider: https://code.claude.com/docs/en/env-vars. It takes no sign-in of Claude then.
    internal static readonly IReadOnlyList<string> Providers =
        ["CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY", "CLAUDE_CODE_USE_ANTHROPIC_AWS", "CLAUDE_CODE_USE_ANTHROPIC_GOOGLE_CLOUD", "CLAUDE_CODE_USE_MANTLE"];
    /// The sign-in of an organisation, which only counts with both.
    internal static readonly IReadOnlyList<string> Federation = ["ANTHROPIC_FEDERATION_RULE_ID", "ANTHROPIC_ORGANIZATION_ID"];
    /// What comes before the sign-in, in the order Claude Code goes by: https://code.claude.com/docs/en/authentication. Then what changes its requests.
    public static readonly IReadOnlyList<string> OfClaude = [.. Providers, Token, Key, "CLAUDE_CODE_OAUTH_TOKEN", Profile, .. Federation, Address, Headers];
    /// What the documentation says the Claude app doesn't take from variables: its page above, and https://code.claude.com/docs/en/desktop for the address.
    internal static readonly IReadOnlyList<string> NotInApp = [Token, Key, Profile, .. Federation, Address];
    /// https://learn.chatgpt.com/docs/config-file/environment-variables. Codex doesn't sign in with OPENAI_API_KEY: load_auth in codex-rs/login/src/auth/manager.rs.
    public static readonly IReadOnlyList<string> OfCodex = [ForRuns, ForCodex];
    /// From the source of Kimi Code: a key for a model, and where it signs in and sends its requests.
    internal static readonly IReadOnlyList<string> KimiAddresses = ["KIMI_CODE_BASE_URL", "KIMI_CODE_OAUTH_HOST", "KIMI_OAUTH_HOST"];
    public static readonly IReadOnlyList<string> OfKimi = ["KIMI_MODEL_API_KEY", .. KimiAddresses];
    /// From the source of Grok Build. The key only counts where nobody is signed in.
    public static readonly IReadOnlyList<string> OfGrok = ["GROK_AUTH", "GROK_AUTH_PATH", GrokKey];
    internal const string GrokKey = "XAI_API_KEY";

    public static IReadOnlyList<(KeyScope, string)> Now()
    {
        var its = Environment.GetEnvironmentVariables();
        var found = Filled(its.Keys.Cast<string>(), n => its[n]).Select(n => (KeyScope.Process, n)).ToList();
        foreach (var (scope, root, path) in new[] { (KeyScope.User, Registry.CurrentUser, "Environment"), (KeyScope.Machine, Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment") })
        {
            using var key = root.OpenSubKey(path);
            found.AddRange(NamesIn(key).Select(n => (scope, n)));
        }
        return found;
    }

    internal static IReadOnlyList<string> NamesIn(RegistryKey? key) => key is null ? [] : Filled(key.GetValueNames(), n => key.GetValue(n));

    /// Only the names go on, as the values can be secret.
    internal static IReadOnlyList<string> Filled(IEnumerable<string> names, Func<string, object?> valueOf) => names.Where(n => Counts(n, valueOf(n) as string)).ToList();

    /// One with nothing in it stands in for nothing, and a provider can be switched off.
    internal static bool Counts(string name, string? value) => value?.Trim() is { Length: > 0 } its
        && !(Providers.Contains(name, StringComparer.OrdinalIgnoreCase) && its.ToLowerInvariant() is "0" or "false" or "no" or "off");

    internal static List<string> WithoutHalf(IEnumerable<string> names)
    {
        var all = names.ToList();
        if (!Federation.All(all.Contains)) all.RemoveAll(Federation.Contains);
        return all;
    }

    /// What a company sets up rather than what somebody left behind. A token that comes with an address belongs to it.
    internal static bool IsSetUp(string name, IReadOnlyCollection<string> all) => Providers.Contains(name) || Federation.Contains(name) || KimiAddresses.Contains(name) || name is Profile or Address or Headers || name is Token or Key && all.Contains(Address);

    /// What the settings of Claude Code bring along: variables, or a program that hands over a key.
    internal static List<string> NamesIn(JsonElement settings)
    {
        List<string> names = [];
        if (settings.Field("env") is { ValueKind: JsonValueKind.Object } env)
            names = WithoutHalf(OfClaude.Where(k => env.EnumerateObject().Any(e => e.Name.Equals(k, StringComparison.OrdinalIgnoreCase) && Counts(k, e.Value.ValueKind == JsonValueKind.String ? e.Value.GetString() : e.Value.GetRawText()))));
        if (settings.Field("apiKeyHelper").Text() is { } helper && helper.Trim().Length > 0) names.Add("apiKeyHelper");
        return names;
    }
}

/// <summary>Looks for what keeps OmniGraft or the accounts from working, and says one next step for each. It changes nothing.
/// The window and `omnigraft doctor` both use this.</summary>
public static class HealthCheck
{
    /// The only addresses that are asked. OmniGraft asks them anyway: for faults of the services, and for updates.
    public static readonly IReadOnlyList<(Uri Address, string Without)> Addresses =
    [
        (new(ServiceStatus.AddressOf(Provider.Claude)!), "OmniGraft can't show faults of Claude."),
        (new(ServiceStatus.AddressOf(Provider.ChatGpt)!), "OmniGraft can't show faults of ChatGPT."),
        (new("https://github.com/Wacns-Projects/omnigraft/releases/latest/download/releases.win.json"), "OmniGraft can't find updates."),
    ];

    /// Said before or beside the check, in the window and in a terminal.
    public static string AsksWith(InternetChoice choice) => choice.Refusal is { } why ? $"The internet isn't tested. {why}" : $"To test the internet it asks {And(Addresses.Select(a => a.Address.Host).ToList())}, which OmniGraft also uses for faults and updates. Your sign-ins aren't used.";

    public static string HeadingOf(HealthLevel level) => level switch { HealthLevel.NeedsYou => "Needs you", HealthLevel.WorthKnowing => "Worth knowing", _ => "Fine" };

    private static IReadOnlyList<(string Name, Func<HealthSources, CancellationToken, Task<IEnumerable<HealthFinding>>> Look)> Checks =>
    [
        .. Enum.GetValues<Provider>().Select(p => (Providers.Label(p), At(from => [App(from, p)]))),
        ("OmniGraft's files", At(OwnFiles)), ("The space on the disk", At(Space)), ("Saved keys", At(Keys)), ("The start with Windows", At(Start)), ("The internet connection", InternetAsync),
    ];

    public static int Count => Checks.Count;

    // To its end here, on its own thread. These are iterators, and would otherwise only begin once nobody watches the time.
    private static Func<HealthSources, CancellationToken, Task<IEnumerable<HealthFinding>>> At(Func<HealthSources, IEnumerable<HealthFinding>> look) => (from, _) => Task.FromResult<IEnumerable<HealthFinding>>(look(from).ToList());

    /// Ends within the time of one check, also when one of them hangs. Stopping it keeps what is already found. Failed hears why a check couldn't be made.
    public static async Task<HealthResult> RunAsync(HealthSources sources, Action<int>? done = null, CancellationToken cancel = default, Action<Exception>? failed = null)
    {
        // Several checks ask for the same app.
        var apps = Enum.GetValues<Provider>().ToDictionary(p => p, p => new Lazy<AppCheck>(() => sources.App(p)));
        var pc = sources with { App = p => apps[p].Value };
        var (gate, found, ready, ended) = (new Lock(), new List<(int At, HealthFinding Its)>(), 0, false);
        // A check that hangs keeps its thread, so it must not be one that others wait for.
        await Task.WhenAll(Checks.Select(async (check, at) =>
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            IEnumerable<HealthFinding> its;
            try
            {
                var look = Task.Factory.StartNew(() => check.Look(pc, stop.Token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
                its = (await look.WaitAsync(sources.AtMost, cancel)).ToList();
            }
            catch (Exception) when (cancel.IsCancellationRequested) { stop.Cancel(); return; }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                failed?.Invoke(e);
                its = [new(HealthLevel.WorthKnowing, $"{check.Name} couldn't be checked", e is TimeoutException ? "It took too long. The other checks aren't affected. Check again in a while." : "The other checks aren't affected. Check again in a while.")];
                stop.Cancel();
            }
            lock (gate)
            {
                if (ended) return;
                found.AddRange(its.Select(f => (at, f)));
                ready++;
                done?.Invoke(ready);
            }
        }));
        lock (gate) { ended = true; return new(found.OrderBy(f => f.Its.Level).ThenBy(f => f.At).Select(f => f.Its).ToList(), ready, Count); }
    }

    private static bool Uses(HealthSources from, Provider app) => from.App(app) is { } its && (its.Desktop ?? its.Command) is not null || Added(from, app) > 0;

    /// A list that can't be read is a finding of its own.
    private static int Added(HealthSources from, Provider app)
    {
        try { return from.Added().Count(a => a.Provider == app && !a.LimitsOnly); }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { return 0; }
    }

    private static string Accounts(int count) => count == 1 ? "1 added account" : $"{count} added accounts";

    internal static HealthFinding App(HealthSources from, Provider app)
    {
        var (its, added, name, command) = (from.App(app), Added(from, app), Providers.Label(app), Apps.CliName(app));
        if (!AppParts.HasDesktop(app)) return Command(app, its, added);
        if (its.Desktop is null && its.Command is null)
            return added == 0 ? new(HealthLevel.Fine, $"{name} isn't installed", "That is fine if you don't use it.")
                : new(HealthLevel.NeedsYou, $"{name} isn't installed", $"{Accounts(added)} of it can't be opened until it is. What is saved for {(added == 1 ? "it" : "them")} stays.",
                    new(HealthPlace.Commands, "Show how to install…", "Run 'omnigraft commands' to see how to install it."));
        static string Version(string? version) => version is null ? "" : " " + version;
        var parts = new[] { its.Desktop is null ? null : "app" + Version(its.DesktopVersion), its.Command is null ? null : $"command {command}{Version(its.CommandVersion)}" }.OfType<string>();
        if (its.Desktop is null && added > 0)
        {
            var tell = $"Install the app from its maker's website. Until then, open {(added == 1 ? "it" : "them")} in a terminal.";
            return new(HealthLevel.WorthKnowing, $"The app of {name} isn't there", $"{Accounts(added)} can't be opened in it. Found: {string.Join(", ", parts)}.", new(HealthPlace.ByHand, "", tell) { Beside = tell });
        }
        var missing = its.Desktop is null ? " The app isn't there, which only matters if you want to open accounts in it." : its.Command is null ? $" The command {command} isn't there, which only matters if you work in a terminal." : "";
        return new(HealthLevel.Fine, $"{name} is installed", $"Found: {string.Join(", ", parts)}.{missing}");
    }

    /// Of these OmniGraft knows only the command, so that is what it names. The app of the same maker can well be there.
    private static HealthFinding Command(Provider app, AppCheck its, int added)
    {
        var (name, program, command) = (Providers.Label(app), Apps.ProgramName(app), Apps.CliName(app));
        var other = its.HasOther ? $" The {name} app for Windows was found, but OmniGraft can't open it as an account yet. Accounts here are of {program}, which has its own sign-in." : "";
        if (its.Command is not null) return new(HealthLevel.Fine, $"{program} is installed", $"Found: command {command}{(its.CommandVersion is { } version ? " " + version : "")}.{other}");
        var title = $"The command of {program} wasn't found";
        return added == 0 ? new(HealthLevel.Fine, title, "That is fine if you don't use it." + other)
            : new(HealthLevel.NeedsYou, title, $"{Accounts(added)} of it can't be opened until it is installed. What is saved for {(added == 1 ? "it" : "them")} stays.{other}",
                new(HealthPlace.Commands, "Show how to install…", "Run 'omnigraft commands' to see how to install it."));
    }

    private static readonly HealthStep ShowFolder = new(HealthPlace.OwnFolder, "Open folder", "Look at the file in the OmniGraft folder named above.");

    private static readonly HealthStep FreeFile = new(HealthPlace.OwnFolder, "Open folder", "Close the program that uses the file, or check in its properties who may read it. It is in the OmniGraft folder named above.")
        { Beside = "Close the program that uses the file, or check in its properties who may read it." };

    private static readonly HealthStep FreeSettings = new(HealthPlace.OwnFolder, "Open folder", FreeFile.Beside + " It is in the OmniGraft folder named above. Then quit OmniGraft from its icon by the clock and open it again, so that your settings count.")
        { Beside = FreeFile.Beside + " Then quit OmniGraft from its icon by the clock and open it again, so that your settings count." };

    private enum Unread { No, Damaged, Held, Denied, Failed }

    private static Unread Look(string file, bool isObject)
    {
        void Read() { if (StrictJson.Read(file, 1 << 24).ValueKind != JsonValueKind.Object && isObject) throw new JsonException(); }
        try
        {
            // One that is only half written is whole a moment later.
            try { Read(); }
            catch (Exception e) when (StrictJson.IsDamage(e)) { Thread.Sleep(300); Read(); }
            return Unread.No;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return Unread.No; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException || StrictJson.IsDamage(e)) { return WhyUnread(e); }
    }

    private static Unread WhyUnread(Exception e) => e switch { UnauthorizedAccessException => Unread.Denied, IOException => Files.IsInUse(e) ? Unread.Held : Unread.Failed, _ => Unread.Damaged };

    private static string Because(Unread why, string file) => why switch
    {
        Unread.Denied => $"OmniGraft has no right to read {file}.", Unread.Held => $"Another program is using {file}.", Unread.Failed => $"Windows couldn't read {file}.", _ => "It looks damaged.",
    };

    private static string ListThatFails(string root) => Look(Path.Combine(root, NewerApps.Accounts), false) != Unread.No && Look(Path.Combine(root, "accounts.json"), false) == Unread.No ? NewerApps.Accounts : "accounts.json";

    internal static IEnumerable<HealthFinding> OwnFiles(HealthSources from)
    {
        var root = from.Root();
        var isFine = true;
        try { from.Added(); }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { isFine = false; }
        if (!isFine)
        {
            yield return new(HealthLevel.NeedsYou, "The list of accounts can't be read", $"Added accounts can't be used until {ListThatFails(root)} in OmniGraft's folder can be read. The accounts' own files aren't affected.", ShowFolder);
        }
        // Reading waits a while for what another program holds. Beside each other, as many can be held.
        var lists = Core.OwnFiles.Lists.Except([.. NewerApps.Both("accounts.json"), "starts.json"]).Append("limits.json").Distinct().ToList();
        var state = new Unread[lists.Count];
        Parallel.For(0, lists.Count, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i => state[i] = Look(Path.Combine(root, lists[i]), lists[i] == "settings.json"));
        var settings = state[lists.IndexOf("settings.json")];
        if (settings is not Unread.No)
        {
            isFine = false;
            yield return new(HealthLevel.NeedsYou, "OmniGraft's settings can't be read", settings == Unread.Damaged
                ? "It uses the original settings instead and writes no log. The next one you change replaces settings.json, so copy that file first if you want to repair it."
                : $"{Because(settings, "settings.json")} If that is still so when OmniGraft starts, it uses the original settings and writes no log. What you change then is added to your own settings once the file can be read.", settings == Unread.Damaged ? ShowFolder : FreeSettings);
        }
        if (!new AccountStarts(root).IsReadable())
        {
            isFine = false;
            yield return new(HealthLevel.NeedsYou, "The terminal options of your accounts can't be read", "No account starts in a terminal until starts.json in OmniGraft's folder can be read, because a command could do more than you allowed. If you move that file away, the options are the original ones again.", ShowFolder);
        }
        // The last figures of each account are no list of the person's.
        var others = lists.Zip(state).Where(l => l.Second != Unread.No && l.First != "settings.json").ToList();
        if (others.Count > 0)
        {
            isFine = false;
            var why = others.Where(o => o.Second != Unread.Damaged).GroupBy(o => o.Second, o => o.First).Select(g => " " + Because(g.Key, And(g.ToList())));
            yield return new(HealthLevel.WorthKnowing, others.Count == 1 ? "A file of OmniGraft can't be read" : $"{others.Count} files of OmniGraft can't be read", $"What is saved in {And(others.Select(o => o.First).ToList())} is missing in OmniGraft, and what needs it may not work.{string.Concat(why)} The accounts' own files aren't affected.",
                others.Any(o => o.Second == Unread.Damaged) ? ShowFolder : FreeFile);
        }
        if (isFine) yield return new(HealthLevel.Fine, "OmniGraft's own files are fine", "The list of accounts and the settings can be read.");
    }

    internal static IEnumerable<HealthFinding> Space(HealthSources from)
    {
        var root = from.Root();
        var step = new HealthStep(HealthPlace.Storage, "Open Storage", "Free some space. In OmniGraft, Settings > Storage shows which caches can be deleted.");
        if (!from.HasRoom(root, 200L << 20)) yield return new(HealthLevel.NeedsYou, "The disk is almost full", "Less than 200 MB are free. Accounts, settings and conversations may not be saved any more.", step);
        else if (!from.HasRoom(root, 1L << 30)) yield return new(HealthLevel.WorthKnowing, "The disk is getting full", "Less than 1 GB is free. Updates and new accounts need some of it.", step);
        else yield return new(HealthLevel.Fine, "There is enough space on the disk");
    }

    internal static IEnumerable<HealthFinding> Keys(HealthSources from)
    {
        var found = new List<HealthFinding>();
        var saved = from.Variables();
        var unused = new List<string>();
        foreach (var (app, names) in new[] { (Provider.Claude, SavedKeys.OfClaude), (Provider.ChatGpt, SavedKeys.OfCodex), (Provider.Kimi, SavedKeys.OfKimi), (Provider.Grok, SavedKeys.OfGrok) })
        {
            var there = names.Select(n => (Name: n, Scopes: saved.Where(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).Select(s => s.Scope).ToHashSet())).Where(n => n.Scopes.Count > 0).ToList();
            var all = SavedKeys.WithoutHalf(there.Select(n => n.Name));
            there.RemoveAll(n => !all.Contains(n.Name));
            if (there.Count == 0) continue;
            if (!Uses(from, app)) { unused.AddRange(all); continue; }
            // Every program gets those that Windows has saved, so the process says nothing new then.
            foreach (var scope in new[] { KeyScope.User, KeyScope.Machine, KeyScope.Process })
                if (there.Where(n => scope == KeyScope.Process ? n.Scopes.SetEquals([KeyScope.Process]) : n.Scopes.Contains(scope)).Select(n => n.Name).ToList() is { Count: > 0 } its)
                    found.AddRange(its.GroupBy(n => SavedKeys.IsSetUp(n, all)).OrderBy(g => g.Key).Select(g => Key(app, scope, g.ToList(), g.Key)));
        }
        var (hasClaude, leftOut) = (Uses(from, Provider.Claude), false);
        if (hasClaude) found.AddRange([.. InSettings(from, out leftOut), .. OfOrganisation(from)]);
        if (found.Count > 0) return found;
        // Only what was looked at.
        var windows = unused.Count == 0 ? "Windows has none saved" : $"{And(unused)} {(unused.Count == 1 ? "is" : "are")} set, but the app that uses {(unused.Count == 1 ? "it" : "them")} isn't here";
        return [new(HealthLevel.Fine, "No saved key stands in for a sign-in", windows + (hasClaude ? ", and the settings of Claude Code have none, neither those of your accounts nor those of an organisation." : ".") + (leftOut ? " Settings inside Linux weren't looked at." : ""))];
    }

    private static string And(IReadOnlyList<string> names) => names.Count < 2 ? string.Concat(names) : string.Join(", ", names.SkipLast(1)) + " and " + names[^1];

    private static string WhatItDoes(Provider app, IReadOnlyList<string> names)
    {
        var all = new List<string>();
        if (names.Contains(SavedKeys.ForRuns)) all.Add($"In runs that ask you nothing, such as codex exec, Codex uses {SavedKeys.ForRuns} instead of your sign-in, and those are billed apart from your plan.");
        if (names.Contains(SavedKeys.ForCodex)) all.Add($"Codex uses {SavedKeys.ForCodex} instead of your sign-in.");
        if (app == Provider.Kimi)
        {
            if (names.Contains("KIMI_MODEL_API_KEY")) all.Add("Kimi Code can use KIMI_MODEL_API_KEY instead of your sign-in, and a key is billed apart from your plan.");
            if (names.Where(SavedKeys.KimiAddresses.Contains).ToList() is { Count: > 0 } its) all.Add($"{And(its)} {(its.Count == 1 ? "has" : "have")} Kimi Code sign in or send its requests to another address.");
        }
        if (app == Provider.Grok)
        {
            if (names.Where(n => n != SavedKeys.GrokKey).ToList() is { Count: > 0 } its) all.Add($"{And(its)} {(its.Count == 1 ? "gives" : "give")} Grok Build another sign-in than yours.");
            if (names.Contains(SavedKeys.GrokKey)) all.Add($"Grok Build uses {SavedKeys.GrokKey} where nobody is signed in, and a key is billed apart from your plan.");
        }
        if (app != Provider.Claude) return string.Join(" ", all);
        List<string> providers = [.. names.Where(SavedKeys.Providers.Contains)], federation = [.. names.Where(SavedKeys.Federation.Contains)];
        if (providers.Count > 0) all.Add($"{And(providers)} {(providers.Count == 1 ? "has" : "have")} Claude Code use a cloud provider instead of your sign-in, and that provider bills you or your company.");
        var keys = names.Where(n => !SavedKeys.Providers.Contains(n) && !SavedKeys.Federation.Contains(n) && n is not (SavedKeys.Address or SavedKeys.Headers or SavedKeys.Profile)).ToList();
        if (keys.Count > 0) all.Add($"Claude Code can use {(names.Count == 1 ? "it" : And(keys))} instead of your sign-in, and an API key is billed apart from your subscription.");
        if (names.Contains(SavedKeys.Profile)) all.Add($"{SavedKeys.Profile} has Claude Code sign in with an Anthropic profile instead.");
        if (federation.Count > 0) all.Add($"{And(federation)} {(federation.Count == 1 ? "has" : "have")} Claude Code sign in through an organisation instead.");
        if (names.Contains(SavedKeys.Address)) all.Add($"{SavedKeys.Address} has Claude Code send its requests to another address.");
        if (names.Contains(SavedKeys.Headers)) all.Add($"{SavedKeys.Headers} adds to each request of Claude Code, which can change who it is for.");
        return string.Join(" ", all);
    }

    private const string AskFirst = "If you didn't set this up yourself, ask whoever did, such as your company, before you change it.";

    /// Where a variable is, and what to do with it there. What is open goes on with the old value.
    private static HealthStep InVariables(KeyScope scope, string todo)
    {
        const string quit = "quit OmniGraft from its icon by the clock", anew = $" Then {quit} and open it again. Do the same with open terminals.", inWindow = $", then {quit} and open it again.";
        return scope switch
        {
            KeyScope.User => new(HealthPlace.Variables, "Open variables", $"Search Windows for 'Edit environment variables for your account' and {todo} there.{anew}") { Beside = $"{char.ToUpperInvariant(todo[0])}{todo[1..]} there{inWindow}" },
            KeyScope.Machine => new(HealthPlace.AllVariables, "Open system properties", $"Search Windows for 'Edit the system environment variables', choose Environment Variables and {todo} under System variables, as an administrator.{anew}")
                { Beside = $"Choose Environment Variables there, and {todo} under System variables, as an administrator{inWindow}" },
            _ => new(HealthPlace.ByHand, "", $"Close the terminal, {quit}, and open both again. If it is still there then, the program that starts them hands it on.")
                { Beside = "Quit OmniGraft from its icon by the clock and open it again. If it is still there then, the program that starts it hands it on." },
        };
    }

    private static HealthFinding Key(Provider app, KeyScope scope, IReadOnlyList<string> names, bool isSetUp)
    {
        var (isOne, does) = (names.Count == 1, WhatItDoes(app, names));
        // Only what the documentation says of the app. It has its own way to be set up for a provider.
        var notInApp = names.Where(SavedKeys.NotInApp.Contains).ToList();
        if (notInApp.Count > 0) does += $" The Claude app doesn't use {(isOne ? "it" : And(notInApp))}, unless the app is set up for another provider.";
        var onPurpose = $" Commands of the default account and those you type yourself get {(isOne ? "it" : "them")}. If that is on purpose, leave it.";
        var copy = isSetUp ? "" : $" Keep a copy if another program needs {(isOne ? "it" : "them")}.";
        var step = isSetUp && scope != KeyScope.Process ? new HealthStep(HealthPlace.ByHand, "", AskFirst) { Beside = AskFirst } : InVariables(scope, isOne ? "delete it" : "delete them");
        return scope switch
        {
            KeyScope.Process => new(HealthLevel.WorthKnowing, $"This start of OmniGraft has {And(names)}", $"{does} Windows hasn't saved {(isOne ? "it" : "them")}. Either you deleted {(isOne ? "it" : "them")} after OmniGraft started, or the program that started OmniGraft has {(isOne ? "it" : "them")}, such as a terminal. Commands of the default account get {(isOne ? "it" : "them")} until then.", step),
            KeyScope.User => new(HealthLevel.WorthKnowing, $"Windows has {And(names)} saved for you", does + onPurpose + copy, step),
            _ => new(HealthLevel.WorthKnowing, $"Windows has {And(names)} saved for everybody on this PC", does + onPurpose + copy, step),
        };
    }

    private const string NotChecked = "couldn't be checked for keys", OfCompany = "Your organisation's settings for Claude Code";

    /// The settings of each account, and what an organisation sends to it. Claude Code keeps that beside them.
    private static List<HealthFinding> InSettings(HealthSources from, out bool leftOut)
    {
        leftOut = false;
        var found = new List<HealthFinding>();
        IReadOnlyList<Account> accounts;
        try { accounts = from.All().Where(a => a is { Provider: Provider.Claude, LimitsOnly: false, IsPlace: false }).ToList(); }
        // Why, and what to do about it, is a finding of its own.
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { return [new(HealthLevel.WorthKnowing, "The settings of Claude Code " + NotChecked, "The list of accounts can't be read.")]; }
        foreach (var account in accounts)
        {
            var home = TokenRecords.Home(account);
            // Looking there would start Linux.
            if (Wsl.IsPath(home)) { leftOut = true; continue; }
            var file = Path.Combine(home, "settings.json");
            var (names, why) = NamesOf(() => StrictJson.Read(file, 1 << 22));
            if (why is { } unread)
                found.Add(new(HealthLevel.WorthKnowing, "The settings of a Claude account " + NotChecked, unread == Unread.Damaged ? "The file looks damaged, so Claude Code may not use what is in it either." : Because(unread, "settings.json"),
                    unread == Unread.Damaged ? new(HealthPlace.File, "Show file", "Open the file and look whether it is damaged.")
                        : new(HealthPlace.File, "Show file", "Close the program that uses the file, or check in its properties who may read it.") { Beside = "Close the program that uses the file, or check in its properties who may read it." }) { Accounts = [account], File = file });
            else if (names.Count > 0)
            {
                var isSetUp = names.Any(n => SavedKeys.IsSetUp(n, names));
                found.Add(new(HealthLevel.WorthKnowing, $"The settings of a Claude account have {And(names)}", WhatItDoes(Provider.Claude, names) + " If that is on purpose, leave it.",
                    new(HealthPlace.File, "Show file", isSetUp ? AskFirst : "Open the file and take the line out.") { Beside = isSetUp ? AskFirst : "" }) { Accounts = [account], File = file });
            }
            found.AddRange(Sent([() => StrictJson.Read(Path.Combine(home, "remote-settings.json"), 1 << 22)], [account]));
        }
        return found;
    }

    private static List<HealthFinding> OfOrganisation(HealthSources from)
    {
        (IReadOnlyList<string> Files, IReadOnlyList<string> Texts) its;
        try { its = from.OfOrganisation(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return [Unknown([])]; }
        return Sent([.. its.Files.Select(f => (Func<JsonElement>)(() => StrictJson.Read(f, 1 << 22))), .. its.Texts.Select(t => (Func<JsonElement>)(() => StrictJson.Parse(System.Text.Encoding.UTF8.GetBytes(t))))], []);
    }

    private static HealthFinding Unknown(IReadOnlyList<Account> accounts) =>
        new(HealthLevel.WorthKnowing, $"{OfCompany} {NotChecked}", "They can't be read, so OmniGraft doesn't know whether they stand in for your sign-in.") { Accounts = accounts };

    private static List<HealthFinding> Sent(IReadOnlyList<Func<JsonElement>> settings, IReadOnlyList<Account> accounts)
    {
        const string tell = "Ask whoever manages Claude Code for you if you want to use your own sign-in.";
        var all = settings.Select(NamesOf).ToList();
        var names = SavedKeys.OfClaude.Append("apiKeyHelper").Where(n => all.Any(a => a.Names.Contains(n))).ToList();
        var found = new List<HealthFinding>();
        if (names.Count > 0) found.Add(new(HealthLevel.WorthKnowing, $"{OfCompany} have {And(names)}", WhatItDoes(Provider.Claude, names) + " Only your organisation can change that.", new(HealthPlace.ByHand, "", tell) { Beside = tell }) { Accounts = accounts });
        if (all.Any(a => a.Why is not null)) found.Add(Unknown(accounts));
        return found;
    }

    /// Without a file there are no names, and nothing is wrong.
    private static (IReadOnlyList<string> Names, Unread? Why) NamesOf(Func<JsonElement> read)
    {
        try { return (SavedKeys.NamesIn(read()), null); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return ([], null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException || StrictJson.IsDamage(e)) { return ([], WhyUnread(e)); }
    }

    internal static IEnumerable<HealthFinding> Start(HealthSources from)
    {
        if (from.StartIsBlocked()) yield return new(HealthLevel.WorthKnowing, "Windows keeps OmniGraft from starting", "OmniGraft is set to start with Windows, but it is turned off in Windows' own list of startup apps.",
            new(HealthPlace.StartupApps, "Open Startup apps", "Open Settings > Apps > Startup in Windows and turn OmniGraft on."));
    }

    private enum Answer { Came, Other, NoName, NoWay, Proxy, NotSafe, TooLate }

    /// Only this one check, for the test of the connection. The clock is another matter.
    public static async Task<HealthFinding> ConnectionAsync(HealthSources from, CancellationToken cancel = default) => (await InternetAsync(from, cancel)).First();

    private static async Task<IEnumerable<HealthFinding>> InternetAsync(HealthSources from, CancellationToken cancel)
    {
        var choice = from.Choice();
        if (choice.Refusal is { } why)
            return [new(choice.Offline ? HealthLevel.WorthKnowing : HealthLevel.NeedsYou, choice.Offline ? "OmniGraft is set to stay offline" : choice.IsUnknown ? "OmniGraft stays offline" : "Your own proxy can't be used",
                choice.Offline ? "Nothing was asked, so this says nothing about your connection. Limits, faults and updates aren't read." : $"Nothing was asked. {why}", AtInternet("change it"))];
        var asked = await Task.WhenAll(Addresses.Select(async a =>
        {
            var (answer, ahead) = await AskAsync(from, a.Address, cancel);
            return (a.Address, a.Without, Answer: answer, Ahead: ahead);
        }));
        // Which way each of them went. Sites among the exceptions say nothing about the proxy.
        var (own, except) = (choice.Proxy == ProxyUse.Own, OwnProxy.Exceptions(choice.Except));
        bool IsThrough(Uri to) => own && !OwnProxy.Excepts(except, to);
        var (through, direct) = (asked.Where(a => IsThrough(a.Address)).ToList(), asked.Where(a => !IsThrough(a.Address)).ToList());
        static string Names(IEnumerable<Uri> of) => And(of.Select(a => a.Host).ToList());
        string Ways(IReadOnlyList<Uri> of) => !own ? "" : string.Concat(new[] { (Of: of.Where(IsThrough).ToList(), Way: "through"), (Of: of.Where(a => !IsThrough(a)).ToList(), Way: "without") }
            .Where(w => w.Of.Count > 0).Select(w => $" {Names(w.Of)} {(w.Of.Count == 1 ? "was" : "were")} asked {w.Way} your own proxy."));
        var (came, other, failed) = (asked.Where(a => a.Answer == Answer.Came).ToList(), asked.Where(a => a.Answer == Answer.Other).ToList(), asked.Where(a => a.Answer is not (Answer.Came or Answer.Other)).ToList());
        var found = new List<HealthFinding>();
        if (came.Count == asked.Length) found.Add(new(HealthLevel.Fine, "The internet connection works", (!own ? $"{Names(asked.Select(a => a.Address))} answered." : direct.Count == 0 ? $"{Names(asked.Select(a => a.Address))} answered through your own proxy."
            : through.Count == 0 ? $"{Names(asked.Select(a => a.Address))} answered without your own proxy, as they are among its exceptions. This says nothing about the proxy."
            : $"{Names(through.Select(a => a.Address))} answered through your own proxy, and {Names(direct.Select(a => a.Address))} without it.") + " Your sign-ins weren't used."));
        // Any answer at all proves that there is a connection.
        else if (through.Count > 0 && direct.Count > 0 && through.All(a => a.Answer == Answer.Proxy))
        {
            var fine = direct.Where(a => a.Answer == Answer.Came).Select(a => a.Address).ToList();
            found.Add(new(HealthLevel.NeedsYou, ProxyRefuses, $"OmniGraft asked {Names(through.Select(a => a.Address))} through your own proxy, and that refused. It may want a sign-in of its own.{(fine.Count > 0 ? $" {Names(fine)} answered without it." : "")}", AtInternet("correct it")));
            AddPart(direct.Where(a => a.Answer is not (Answer.Came or Answer.Other)).ToList(), direct.Where(a => a.Answer == Answer.Other).ToList());
        }
        else if (failed.Count == asked.Length) found.Add(NoConnection(failed.GroupBy(f => f.Answer).MaxBy(g => g.Count())!.Key, own && through.Count == 0 ? ProxyUse.None : choice.Proxy, asked.Any(a => from.UsesProxy(a.Address)), ProxyVariable(from, "HTTPS_PROXY", "ALL_PROXY"), ProxyVariable(from, "HTTP_PROXY") is not null));
        else AddPart(failed, other);
        void AddPart(List<(Uri Address, string Without, Answer Answer, TimeSpan? Ahead)> failed, List<(Uri Address, string Without, Answer Answer, TimeSpan? Ahead)> other)
        {
            var isProxys = failed.Any(f => IsThrough(f.Address));
            if (failed.Count > 0) found.Add(new(HealthLevel.WorthKnowing, $"{Names(failed.Select(f => f.Address))} can't be reached", $"{string.Join(" ", failed.Select(f => f.Without))}{Ways([.. failed.Select(f => f.Address)])} "
                + (isProxys ? "The proxy may be out of reach, or block that." : through.Count > 0 && through.All(a => a.Answer == Answer.Proxy) ? "It may be down for a while, or your network blocks it." : "Other sites answer, so it may be down for a while, or your network blocks it."), isProxys ? AtInternet("look at your proxy") : null));
            if (other.Count > 0) found.Add(new(HealthLevel.WorthKnowing, $"{Names(other.Select(f => f.Address))} didn't answer as expected", $"{string.Join(" ", other.Select(f => f.Without))}{Ways([.. other.Select(f => f.Address)])} There is a connection, but the answer isn't what OmniGraft needs. There may be a fault for a while, or your network blocks it."));
        }
        // The one that is nearest, as an answer can have waited somewhere on its way. That of the site itself if there is one.
        if ((came.Count > 0 ? came : other).Select(a => a.Ahead).OfType<TimeSpan>().ToList() is { Count: > 0 } times) found.Add(Clock(times.MinBy(t => t.Duration())));
        return found;
    }

    private static async Task<(Answer, TimeSpan? Ahead)> AskAsync(HealthSources from, Uri address, CancellationToken cancel)
    {
        try
        {
            using var answer = await from.Ask(address, cancel);
            if (answer.StatusCode == HttpStatusCode.ProxyAuthenticationRequired) return (Answer.Proxy, null);
            return (IsOfUse(address, answer) ? Answer.Came : Answer.Other, answer.Headers.Date is { } date ? from.Now() - date - (answer.Headers.Age ?? TimeSpan.Zero) : null);
        }
        catch (HttpRequestException e)
        {
            return (e switch
            {
                { StatusCode: HttpStatusCode.ProxyAuthenticationRequired } or { HttpRequestError: HttpRequestError.ProxyTunnelError } => Answer.Proxy,
                { HttpRequestError: HttpRequestError.NameResolutionError } => Answer.NoName, { HttpRequestError: HttpRequestError.SecureConnectionError } => Answer.NotSafe, _ => Answer.NoWay,
            }, null);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return (Answer.TooLate, null); }
    }

    /// GitHub leads on to where the file is.
    private static bool IsOfUse(Uri address, HttpResponseMessage answer) => answer.StatusCode == HttpStatusCode.OK
        || address.Host == "github.com" && answer.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect
            && answer.Headers.Location is { } to && new Uri(address, to) is { Scheme: "https" } its && (its.Host == "github.com" || its.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    /// The variable that .NET takes the proxy for such addresses from. With one, the proxy settings of Windows don't count. Only its name: the value can hold a password.
    private static (string Name, KeyScope Scope)? ProxyVariable(HealthSources from, params string[] names)
    {
        IReadOnlyList<(KeyScope Scope, string Name)> all;
        try { all = from.Variables(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
        bool Has(KeyScope scope, string name) => all.Any(v => v.Scope == scope && v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return names.FirstOrDefault(n => Has(KeyScope.Process, n)) is { } name
            ? (name, Has(KeyScope.User, name) ? KeyScope.User : Has(KeyScope.Machine, name) ? KeyScope.Machine : KeyScope.Process) : null;
    }

    private const string ProxyRefuses = "The proxy lets nothing through";
    private static HealthStep AtInternet(string what) => new(HealthPlace.Internet, "Open Internet settings", $"Open OmniGraft and {what} under Settings > Windows and updates > Internet.");

    private static HealthFinding NoConnection(Answer why, ProxyUse use, bool usesProxy, (string Name, KeyScope Scope)? variable, bool hasPlainOne)
    {
        // What Windows and the variables say doesn't count then.
        if (use != ProxyUse.Windows) (usesProxy, variable, hasPlainOne) = (use == ProxyUse.Own, null, false);
        const string title = "There is no internet connection", then = " Usage, updates and sign-ins need a connection.";
        var proxy = use == ProxyUse.Own ? AtInternet("correct it") : variable is { } set ? InVariables(set.Scope, "correct or delete it") : new HealthStep(HealthPlace.Proxy, "Open proxy settings", "Open Settings > Network & internet > Proxy in Windows.");
        var sends = use == ProxyUse.Own ? "OmniGraft goes through your own proxy" : variable is { } its ? $"The environment variable {its.Name} sends everything OmniGraft does through a proxy" : "Windows sends everything through a proxy";
        return why switch
        {
            Answer.Proxy => new(HealthLevel.NeedsYou, ProxyRefuses, $"{sends}, and that refused. It may want a sign-in of its own.{then}", proxy),
            Answer.NotSafe => new(HealthLevel.NeedsYou, "No safe connection can be made", "The sites were reached, but not in a way that can be trusted. Often the clock of this PC is wrong, or a network wants you to sign in to it first." + then,
                new(HealthPlace.Clock, "Open date and time", "Open Settings > Time & language > Date & time in Windows and choose Sync now.")),
            _ when usesProxy => new(HealthLevel.NeedsYou, title, $"Nothing answered. {sends}, which may be out of reach.{then}", proxy),
            _ => new(HealthLevel.NeedsYou, title, (why == Answer.TooLate ? "The sites took too long to answer." : "None of the sites that were asked could be reached.")
                // .NET then takes no proxy from Windows at all, and this one isn't for safe addresses.
                + (hasPlainOne && variable is null ? " The environment variable HTTP_PROXY is set, so OmniGraft doesn't use the proxy settings of Windows." : "") + then,
                new(HealthPlace.Network, "Open network settings", "Open Settings > Network & internet in Windows.")),
        };
    }

    internal static readonly TimeSpan ClockMayBeOff = TimeSpan.FromMinutes(5);

    private static HealthFinding Clock(TimeSpan ahead)
    {
        if (ahead.Duration() <= ClockMayBeOff) return new(HealthLevel.Fine, "The clock of this PC is right");
        var off = ahead.Duration() switch { { TotalDays: >= 2 } t => $"{Math.Round(t.TotalDays)} days", { TotalHours: >= 2 } t => $"{Math.Round(t.TotalHours)} hours", var t => $"{Math.Round(t.TotalMinutes)} minutes" };
        return new(HealthLevel.NeedsYou, $"The clock of this PC is {off} {(ahead > TimeSpan.Zero ? "ahead" : "behind")}", "Sign-ins can fail, and the times of resets are wrong.",
            new(HealthPlace.Clock, "Open date and time", "Open Settings > Time & language > Date & time in Windows and choose Sync now."));
    }
}
