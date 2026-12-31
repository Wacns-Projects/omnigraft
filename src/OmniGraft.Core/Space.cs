using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace OmniGraft.Core;

/// <summary>What files are for. Only Caches can be deleted, and Other is everything that isn't known.</summary>
public enum SpaceKind { Conversations, Caches, AppFiles, Extensions, Browser, Copies, Other }

/// <summary>The room some folders take. The kinds add up to the whole.</summary>
public sealed record SpaceUse(IReadOnlyDictionary<SpaceKind, long> Kinds, IReadOnlyDictionary<CacheKind, long> Caches, int Files, int Unread, DateTimeOffset? LastUsed)
{
    public static readonly SpaceUse None = new(new Dictionary<SpaceKind, long>(), new Dictionary<CacheKind, long>(), 0, 0, null);
    public long Total => Kinds.Values.Sum();
    public long Of(SpaceKind kind) => Kinds.GetValueOrDefault(kind);
    /// Links that weren't followed.
    public int Links { get; init; }
    public bool IsEmpty => Files == 0 && Unread == 0 && Links == 0;
}

/// <summary>Notes say which of the account's folders weren't measured, and why.</summary>
public sealed record AccountSpace(Account Account, SpaceUse Use, IReadOnlyList<string> Notes)
{
    /// Neither another tool's folder that is only read nor one that the person made is ever cleaned.
    public long CanFree => Account.LimitsOnly || Account.IsPersonsFolder ? 0 : Use.Of(SpaceKind.Caches);
}

/// <summary>The folder of an account that was removed while its files were kept.</summary>
public sealed record LeftSpace(string Folder, Provider App, string Name, SpaceUse Use, bool HasSignIn)
{
    /// Some of its paths are too long for the Recycle Bin.
    public bool IsTooLong { get; init; }
}

/// <summary>What was measured so far. Files, Now and At are of the measuring itself: an account is At, and anything else that is measured has its name in Now.</summary>
public sealed record SpaceReport(IReadOnlyList<AccountSpace> Accounts, SpaceUse Own, IReadOnlyList<LeftSpace> Left, bool IsWhole, TimeSpan Took, int Files = 0, string Now = "")
{
    public long Total => Accounts.Sum(a => a.Use.Total) + Own.Total + Left.Sum(l => l.Use.Total);
    public long CanFree => Accounts.Sum(a => a.CanFree);
    /// Why there may be leftover folders that aren't listed.
    public string? LeftProblem { get; init; }
    public Account? At { get; init; }
    /// What OmniGraft's own files are. Only set when they were measured.
    public IReadOnlyDictionary<OwnKind, long> OwnKinds { get; init; } = new Dictionary<OwnKind, long>();
    /// Its logs and leftovers.
    public long CanFreeOwn => OwnKinds.Where(k => OwnFiles.Deletable.Contains(k.Key)).Sum(k => k.Value);
}

/// <summary>What came of deleting caches. Stayed counts files and folders that were in use.</summary>
public sealed record CleanResult(long Freed, int Stayed, IReadOnlyList<string> Open)
{
    /// The caches that are there now.
    public IReadOnlyDictionary<CacheKind, long> Caches { get; init; } = new Dictionary<CacheKind, long>();
    /// What is there now of OmniGraft's own files that can be deleted. Null when that isn't known.
    public IReadOnlyDictionary<OwnKind, long>? Own { get; init; }
    /// Why it stopped before the end.
    public string? Problem { get; init; }
}

/// <summary>Measures the accounts' folders and deletes caches in them. No link is followed, and nothing inside Linux or on another computer is touched.</summary>
public sealed class Space
{
    internal sealed record Usual(IReadOnlyList<string> Data, IReadOnlyList<string> Homes);
    private enum Part { Rest, App, Command, Browser, Own }
    private sealed record Place(string Folder, Part Part, Provider App);

    private readonly AccountStore store;
    private readonly Func<Provider, Usual> usual;
    private readonly Func<Account, bool> runs;

    public Space(AccountStore store) : this(store, UsualOf, IsOpen) { }
    /// Tests say where the default accounts are, and which ones run.
    internal Space(AccountStore store, Func<Provider, Usual> usual, Func<Account, bool> runs) => (this.store, this.usual, this.runs) = (store, usual, runs);

    /// Tests put a link in the place of a folder that is about to be emptied.
    internal Action<string>? Emptying { get; init; }

    internal static Usual UsualOf(Provider app) => new(app switch
    {
        Provider.Claude => [Usage.DefaultClaudeData()],
        // Its pages are in a folder of their own inside.
        Provider.ChatGpt => Apps.ChatGptFamilies.Select(f => Path.Combine(Apps.Local, $@"Packages\{f}\LocalCache\Roaming\Codex")).Append(Path.Combine(Apps.Roaming, "Codex"))
            .SelectMany(f => new[] { f, Path.Combine(f, "web", "Codex") }).ToList(),
        Provider.Antigravity => [Path.Combine(Apps.Roaming, "Antigravity")],
        // All accounts share it.
        Provider.Kimi => [Path.Combine(Apps.Local, AppCaches.OfKimi)],
        _ => [],
    // With CODEX_HOME set, ChatGPT and the command can use different ones.
    }, [.. (app == Provider.ChatGpt ? Launcher.UsualCodexHomes : []).Prepend(TokenRecords.Home(Account.Default(app))).Select(Files.Full).Distinct(StringComparer.OrdinalIgnoreCase)]);

    private static bool IsOpen(Account account)
    {
        var processes = Running.Snapshot();
        var all = System.Diagnostics.Process.GetProcessesByName(NameOf(account.Provider));
        foreach (var process in all) process.Dispose();
        return IsOpen(account, processes, all.Length, exe => Directory.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "resources")));
    }

    private static string NameOf(Provider app) => app switch { Provider.Claude => "claude", Provider.ChatGpt => "ChatGPT", Provider.Antigravity => "Antigravity", _ => Apps.CliName(app) };

    /// Stricter than Running.Find, which knows one installed copy of the app and passes over programs that Windows doesn't let it see, such as one started as administrator.
    internal static bool IsOpen(Account account, IReadOnlyList<Running.Entry> processes, int running, Func<string, bool> hasResources)
    {
        if (!AppParts.HasDesktop(account.Provider)) return false;
        var its = processes.Where(p => Path.GetFileNameWithoutExtension(p.Exe).Equals(NameOf(account.Provider), StringComparison.OrdinalIgnoreCase)).ToList();
        if (running > its.Count) throw new GraftException(Phrase.Of($"Windows doesn’t say which {Providers.Label(account.Provider)} is open, so its caches stay. Quit it, or try again."));
        // The claude command has the same name, but none of the files of an app beside it.
        return its.Any(p => (p.Exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) || hasResources(p.Exe)) && Running.FindEntry(account, [p], new(p.Exe, null)) is not null);
    }

    /// Blocks until all is measured or it is cancelled, and then hands back what was finished. It leaves the disk and the processor to others.
    public SpaceReport Measure(IReadOnlyList<Account> accounts, IProgress<SpaceReport> progress, CancellationToken cancel)
    {
        SpaceReport? report = null;
        ExceptionDispatchInfo? problem = null;
        var thread = new Thread(() =>
        {
            // THREAD_MODE_BACKGROUND_BEGIN: reading from the disk waits for other programs too. It ends with the thread.
            SetThreadPriority(GetCurrentThread(), 0x00010000);
            try { report = MeasureHere(accounts, progress, cancel); }
            catch (Exception e) { problem = ExceptionDispatchInfo.Capture(e); }
        }) { IsBackground = true, Name = nameof(Measure) };
        thread.Start();
        thread.Join();
        problem?.Throw();
        return report!;
    }

    private SpaceReport MeasureHere(IReadOnlyList<Account> accounts, IProgress<SpaceReport> progress, CancellationToken cancel)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (measured, left, own) = (new List<AccountSpace>(), new List<LeftSpace>(), SpaceUse.None);
        string? problem = null;
        IReadOnlyList<string> leftFolders = [];
        IReadOnlyDictionary<OwnKind, long> ownKinds = new Dictionary<OwnKind, long>();
        try { leftFolders = store.LeftFolders(); }
        catch (GraftException e) { problem = e.Message; }
        var places = accounts.Select(a => (Account: a, Places: PlacesOf(a))).ToList();
        // A folder inside another one that is measured counts only once, for itself.
        var apart = places.SelectMany(p => p.Places).Select(p => p.Folder).Concat(leftFolders).Append(store.Root).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // The files that were counted, as Claude Code gives some of them several names.
        var known = new HashSet<(uint, long)>();
        var (files, told, now, at) = (0, TimeSpan.MinValue, "", (Account?)null);
        SpaceReport Report(bool isWhole) => new([.. measured], own, [.. left], isWhole, watch.Elapsed, files, now) { LeftProblem = problem, At = at, OwnKinds = ownKinds };
        void Seen()
        {
            files++;
            if (files > 1 && watch.Elapsed - told < TimeSpan.FromMilliseconds(250)) return;
            told = watch.Elapsed;
            progress.Report(Report(false));
        }
        try
        {
            foreach (var (account, folders) in places)
            {
                at = account;
                var (tally, notes) = (new Tally(), new List<string>());
                foreach (var place in folders)
                    if (done.Add(place.Folder) && WhyNot(place.Folder) is var why)
                        if (why is null) Walk(place, tally, apart, known, Seen, cancel); else if (why.Length > 0) notes.Add(why);
                measured.Add(new(account, tally.ToUse(), notes));
                progress.Report(Report(false));
            }
            at = null;
            foreach (var folder in leftFolders)
            {
                now = Phrase.Of("Folders of removed accounts");
                var app = Enum.GetValues<Provider>().First(p => Path.GetFileName(Path.GetDirectoryName(folder))!.Equals(Providers.Key(p), StringComparison.OrdinalIgnoreCase));
                var tally = new Tally();
                foreach (var place in InProfile(folder, app)) if (WhyNot(place.Folder) is null) Walk(place, tally, [.. apart, .. InProfile(folder, app).Select(p => p.Folder)], known, Seen, cancel);
                if (!Directory.Exists(folder)) continue;
                // In the bin its name is longer by the ".1".
                left.Add(new(folder, app, Path.GetFileName(folder), tally.ToUse(), HasSignIn(folder, app)) { IsTooLong = tally.Longest + 2 > RecycleBin.Longest });
            }
            now = "OmniGraft";
            // Both at once, so that a stopped measuring never tells of files that aren't in the total.
            var (rest, kinds) = (new Tally(), new Dictionary<OwnKind, long>());
            if (WhyNot(store.Root) is null) Walk(new(store.Root, Part.Own, default), rest, apart, known, Seen, cancel, own: kinds);
            (own, ownKinds) = (rest.ToUse(), kinds);
            now = "";
            return Report(true);
        }
        catch (OperationCanceledException) { now = ""; return Report(false); }
    }

    /// The folders of an account, whether or not they are there.
    private List<Place> PlacesOf(Account account)
    {
        var app = account.Provider;
        if (account.IsDefault)
        {
            var its = usual(app);
            return [.. its.Data.Select(d => new Place(Files.Full(d), Part.App, app)), .. its.Homes.Select(h => new Place(Files.Full(h), Part.Command, app))];
        }
        var (data, home) = (Files.Full(account.DataDir!), Files.Full(account.HomeDir!));
        // It is asked for the file only when that starts no Linux.
        if (account.LimitsOnly) return [new(data, WhyNot(data) is null && File.Exists(Path.Combine(data, "Local State")) ? Part.App : Part.Command, app)];
        // What is beside it isn't ours either.
        if (account.IsPersonsFolder) return [new(home, Part.Command, app), .. account.InPersonsHome ? new[] { new Place(data, Part.App, app) } : []];
        var parent = Path.GetDirectoryName(home)!;
        var isOurs = Files.Same(Path.GetDirectoryName(parent) ?? "", Path.Combine(store.Root, "profiles", Providers.Key(app)));
        return [new(data, Part.App, app), new(home, Part.Command, app), new(OwnBrowser.FolderOf(account), Part.Browser, app), .. isOurs ? new[] { new Place(parent, Part.Rest, app) } : []];
    }

    private static Place[] InProfile(string folder, Provider app) =>
        [new(Path.Combine(folder, "data"), Part.App, app), new(Path.Combine(folder, "home"), Part.Command, app), new(Path.Combine(folder, OwnBrowser.FolderName), Part.Browser, app), new(folder, Part.Rest, app)];

    /// Null when the folder can be measured, and empty when it isn't there. Decided by the text alone where a look would start Linux or wait for another computer.
    private string? WhyNot(string folder)
    {
        if (Wsl.IsPath(folder)) return Phrase.Of("A folder inside Linux isn’t measured, as that would start Linux.");
        if (!TokenPlaces.IsLocal(folder)) return Phrase.Of("A folder on another computer isn’t measured.");
        // Someone may have moved an account to another drive and left a link.
        for (var at = folder; at is not null; at = Files.IsInside(at, store.Root) ? Path.GetDirectoryName(at) : null)
            if (Files.IsLink(at)) return Phrase.Of("A folder that is a link to another place isn’t measured.");
        return Directory.Exists(folder) ? null : "";
    }

    /// Whether a sign-in is surely in there. Only that is told, and nothing of it is kept.
    private static bool HasSignIn(string folder, Provider app)
    {
        var (data, home) = (Path.Combine(folder, "data"), Path.Combine(folder, "home"));
        return !Files.IsLink(data) && !Files.IsLink(home) && SignIn.Read(app, data, home).SignedIn == true;
    }

    private sealed class Tally
    {
        public readonly Dictionary<SpaceKind, long> Kinds = [];
        public readonly Dictionary<CacheKind, long> Caches = [];
        public int Files, Unread, Links, Longest;
        public DateTime Newest;

        public long Add(FileInfo file, bool isKnown, SpaceKind kind, CacheKind? cache)
        {
            var size = isKnown ? 0 : SizeOf(file);
            Kinds[kind] = Kinds.GetValueOrDefault(kind) + size;
            if (cache is { } its) Caches[its] = Caches.GetValueOrDefault(its) + size;
            Files++;
            if (file.LastWriteTimeUtc > Newest) Newest = file.LastWriteTimeUtc;
            return size;
        }

        public SpaceUse ToUse() => new(Kinds, Caches, Files, Unread, Files == 0 ? null : new DateTimeOffset(Newest, TimeSpan.Zero)) { Links = Links };
    }

    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    /// Without calling itself, as folders can be very deep. Folders that are measured apart are left out.
    private static void Walk(Place place, Tally tally, HashSet<string> apart, HashSet<(uint, long)> known, Action seen, CancellationToken cancel, CacheKind? cache = null, Dictionary<OwnKind, long>? own = null)
    {
        var caches = CachesOf(place).ToDictionary(c => c.Path, c => c.Kind, StringComparer.OrdinalIgnoreCase);
        var todo = new Stack<(string Folder, string[] Names, SpaceKind? Kind, CacheKind? Cache)>();
        todo.Push((place.Folder, [], null, cache));
        while (todo.TryPop(out var at))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var ids = Files.IdsIn(at.Folder);
                foreach (var entry in new DirectoryInfo(at.Folder).EnumerateFileSystemInfos("*", Everything))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) { tally.Links++; continue; }
                    tally.Longest = Math.Max(tally.Longest, entry.FullName.Length);
                    // Nothing is told apart any deeper than this.
                    var names = at.Kind is null && at.Names.Length < 5 ? [.. at.Names, entry.Name] : at.Names;
                    if (entry is FileInfo file)
                    {
                        var size = tally.Add(file, ids.TryGetValue(file.Name, out var id) && !known.Add(id), at.Kind ?? KindOf(place, names) ?? SpaceKind.Other, at.Cache);
                        if (own is not null && OwnFiles.KindOf(Path.GetRelativePath(place.Folder, file.FullName).Split('\\'), file.LastWriteTimeUtc, DateTime.UtcNow) is var what) own[what] = own.GetValueOrDefault(what) + size;
                        seen();
                    }
                    else if (!apart.Contains(entry.FullName))
                        todo.Push(at.Cache is null && caches.TryGetValue(entry.FullName, out var its) ? (entry.FullName, names, SpaceKind.Caches, its)
                            : (entry.FullName, names, at.Kind ?? KindOf(place, names), at.Cache));
                }
            }
            // It went meanwhile, which is no fault.
            catch (DirectoryNotFoundException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { tally.Unread++; }
        }
    }

    private static IEnumerable<(string Path, CacheKind Kind)> CachesOf(Place place) => place.Part switch
    {
        Part.App => AppCaches.In(place.Folder),
        Part.Browser => BrowsersIn(place.Folder).SelectMany(AppCaches.In),
        _ => [],
    };

    private static string[] BrowsersIn(string folder) => AppCaches.IsFolder(folder) ? [Path.Combine(folder, "edge"), Path.Combine(folder, "chrome")] : [];

    /// The kind of what has these names below the folder, or null as long as that isn't known.
    private static SpaceKind? KindOf(Place place, string[] names)
    {
        switch (place.Part)
        {
            case Part.Browser: return SpaceKind.Browser;
            case Part.Own: return names is ["speech", ..] ? SpaceKind.AppFiles : names is ["profiles", ..] ? SpaceKind.Other : SpaceKind.Copies;
            case Part.App:
                while (true)
                    if (names is ["Partitions", _, _, ..]) names = names[2..];
                    else if (names.Length > 1 && AppCaches.ProfileName().IsMatch(names[0])) names = names[1..];
                    else break;
                return names.Length == 0 ? null : OfApp.TryGetValue(names[0], out var its) ? its : null;
            case Part.Command:
                if (place.App == Provider.Antigravity)
                {
                    if (names is [".gemini", ..]) names = names[1..];
                    if (names.Length > 1 && names[0].StartsWith("antigravity", StringComparison.OrdinalIgnoreCase)) names = names[1..];
                }
                return names.Length == 0 ? null : (place.App switch { Provider.Claude => OfClaudeCode, Provider.ChatGpt => OfCodex, Provider.Antigravity => OfAgy, Provider.Kimi => OfKimi, Provider.Grok => OfGrok, _ => [] }).TryGetValue(names[0], out var kind) ? kind : null;
            default: return null;
        }
    }

    private static Dictionary<string, SpaceKind> Named(params (SpaceKind Kind, string Names)[] all) =>
        all.SelectMany(a => a.Names.Split('|').Select(n => (n, a.Kind))).ToDictionary(a => a.n, a => a.Kind, StringComparer.OrdinalIgnoreCase);

    // Only to show. What is left out here is shown as Other.
    private static readonly Dictionary<string, SpaceKind> OfApp = Named(
        (SpaceKind.Conversations, "local-agent-mode-sessions|claude-code-sessions"),
        (SpaceKind.Extensions, "Claude Extensions|Extensions"),
        (SpaceKind.AppFiles, "vm_bundles|claude-code|claude-code-vm|logs|Crashpad|codex-browser-app|component_crx_cache|extensions_crx_cache|WidevineCdm|WasmTtsEngine|CertificateRevocation|OnDeviceHeadSuggestModel"
            + "|ActorSafetyLists|Safe Browsing|BrowserMetrics|DeferredBrowserMetrics|BrowserMetrics-spare.pma|hyphen-data|ZxcvbnData|OptimizationHints|PKIMetadata|Subresource Filter|Crowd Deny|SafetyTips"));
    private static readonly Dictionary<string, SpaceKind> OfClaudeCode = Named(
        (SpaceKind.Conversations, "projects|file-history|history.jsonl|sessions|tasks|todos|plans|uploads|paste-cache|image-cache"), (SpaceKind.Extensions, "plugins|skills"));
    // .tmp also holds the marketplaces that the person added.
    private static readonly Dictionary<string, SpaceKind> OfCodex = Named(
        (SpaceKind.Conversations, "sessions|archived_sessions|history.jsonl|attachments|thread_history_1.sqlite"), (SpaceKind.Extensions, "plugins|skills|vendor_imports|.tmp"), (SpaceKind.AppFiles, "packages|.sandbox-bin"));
    private static readonly Dictionary<string, SpaceKind> OfAgy = Named(
        (SpaceKind.Conversations, "brain|conversations|implicit"), (SpaceKind.Extensions, "skills|extensions|plugins"), (SpaceKind.AppFiles, "bin|builtin|log|logs"));
    // From the makers' own descriptions of these folders. Their worktrees hold work of the person.
    private static readonly Dictionary<string, SpaceKind> OfKimi = Named(
        (SpaceKind.Conversations, "sessions|session_index.jsonl|database|user-history"), (SpaceKind.Extensions, "plugins|skills"), (SpaceKind.AppFiles, "bin|locks|logs|updates"));
    private static readonly Dictionary<string, SpaceKind> OfGrok = Named(
        (SpaceKind.Conversations, "sessions|trace-exports"), (SpaceKind.Extensions, "plugins|installed-plugins|plugin-data|marketplace-cache|skills"),
        (SpaceKind.AppFiles, "bin|bundled|crash|debug|docs|downloads|leader.log|logs|models_cache.json|vendor|version.json"));

    /// On the disk, which is less than the length for what Windows compresses or leaves holes in.
    private static long SizeOf(FileInfo file)
    {
        if ((file.Attributes & (FileAttributes.Compressed | FileAttributes.SparseFile)) == 0) return file.Length;
        var low = GetCompressedFileSize(file.FullName, out var high);
        return low == uint.MaxValue && Marshal.GetLastPInvokeError() != 0 ? file.Length : ((long)high << 32) + low;
    }

    /// Deletes what AppCaches lists in the folders of one account, for good. An app that is open keeps its caches.
    public CleanResult Clean(Account account)
    {
        var changed = Phrase.Of("This account was removed or changed meanwhile, so its caches stay. Measure again.");
        if (account.IsPlace || account.IsExport) throw new GraftException(Account.OnlyRead);
        // What was measured can be days old, and the folder can belong to another tool by now.
        account = store.Listed(account) ?? throw new GraftException(changed);
        account.RefuseIfOnlyRead();
        var (freed, stayed, open, problem) = (0L, 0, new List<string>(), (string?)null);
        foreach (var place in PlacesOf(account).Where(p => p.Part is Part.App or Part.Browser && WhyNot(p.Folder) is null))
        {
            var isApp = place.Part == Part.App;
            foreach (var data in isApp ? [place.Folder] : BrowsersIn(place.Folder))
            {
                if (problem is not null) break;
                // Before anything is looked at. Whatever has another path later isn't what was looked at.
                var real = Files.Real(data);
                if (WhyNot(data) is not null) continue;
                var caches = AppCaches.In(data);
                if (caches.Count == 0) continue;
                // Asked now and not when it was measured. When Windows can't say, this throws and nothing is deleted.
                if (isApp && runs(account)) { Say(Providers.Label(account.Provider)); continue; }
                if (store.Listed(account) is null) { problem = changed; break; }
                string RealOf(string folder) => Path.Combine(real, Path.GetRelativePath(data, folder));
                var aside = new List<(string Folder, string From)>();
                foreach (var (folder, _) in caches)
                {
                    if (problem is not null) break;
                    if (AppCaches.IsLeft(folder)) { Empty(folder, RealOf(folder)); continue; }
                    // Not every app holds this file, but one that does is open.
                    if (AccountStore.IsHeld(data)) { Say(isApp ? Providers.Label(account.Provider) : Phrase.Of("Its own browser")); break; }
                    var to = AccountStore.Aside(folder);
                    // Windows refuses while a file in it is open, so a cache goes whole or not at all, and while the name is still taken. An app that starts now makes a new one.
                    try { Directory.Move(folder, to); aside.Add((to, folder)); }
                    catch (DirectoryNotFoundException) { continue; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { stayed++; continue; }
                    if (IsReplaced(to, RealOf(to))) Stop(folder);
                }
                foreach (var (folder, from) in aside)
                {
                    if (problem is null) Empty(folder, RealOf(folder));
                    if (problem is not null && Directory.Exists(folder))
                        try { Directory.Move(folder, from); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem += " " + Phrase.Of($"“{Path.GetFileName(from)}” is called “{Path.GetFileName(folder)}” now."); }
                }
            }
        }
        var (rest, known) = (new Tally(), new HashSet<(uint, long)>());
        foreach (var place in PlacesOf(account).Where(p => p.Part is Part.App or Part.Browser && WhyNot(p.Folder) is null))
            foreach (var (folder, kind) in CachesOf(place)) Walk(new(folder, Part.Rest, account.Provider), rest, [], known, () => { }, default, kind);
        return new(freed, stayed, open) { Caches = rest.Caches, Problem = problem };

        void Say(string what) { if (!open.Contains(what)) open.Add(what); }
        void Stop(string folder) => problem = Phrase.Of($"“{Path.GetFileName(folder)}” was replaced by a link or another folder meanwhile, so OmniGraft stopped there.");
        void Empty(string folder, string real)
        {
            var (size, kept, replaced) = Erase(folder, real);
            freed += size;
            stayed += kept;
            if (replaced is not null) Stop(replaced);
        }
    }

    /// What CleanOwn takes.
    public static IReadOnlyList<OwnKind> DeletableOwn => OwnFiles.Deletable;

    /// Deletes OmniGraft's own logs or leftovers, for good. Nothing else can be asked for, and every file is looked at again.
    public CleanResult CleanOwn(IReadOnlyCollection<OwnKind> kinds)
    {
        if (kinds.Except(OwnFiles.Deletable).Any()) throw new GraftException(Phrase.Of("OmniGraft deletes only its logs and leftovers here."));
        var (freed, stayed, real) = (0L, 0, Files.Real(store.Root));
        if (WhyNot(store.Root) is not null) return new(0, 0, []);
        foreach (var place in OwnFiles.Places)
        {
            var folder = Path.Combine(store.Root, place);
            if (!Directory.Exists(folder) || Files.IsLink(folder)) continue;
            Emptying?.Invoke(folder);
            try
            {
                using var held = Files.Hold(folder, Path.Combine(real, place));
                if (held is null) return new(freed, stayed, []) { Own = OwnNow(), Problem = Phrase.Of($"“{Path.GetFileName(folder)}” was replaced by a link or another folder meanwhile, so OmniGraft stopped there.") };
                foreach (var file in new DirectoryInfo(folder).GetFiles("*", Everything))
                {
                    if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || !kinds.Contains(OwnFiles.KindOf(place.Length == 0 ? [file.Name] : [place, file.Name], file.LastWriteTimeUtc, DateTime.UtcNow))) continue;
                    try { var size = SizeOf(file); file.Delete(); freed += size; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { stayed++; }
                }
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { stayed++; }
        }
        return new(freed, stayed, []) { Own = OwnNow() };
    }

    /// The same files that CleanOwn looks at. Null when one of the folders can't be read.
    private Dictionary<OwnKind, long>? OwnNow()
    {
        var its = OwnFiles.Deletable.ToDictionary(k => k, _ => 0L);
        foreach (var place in OwnFiles.Places)
        {
            var folder = Path.Combine(store.Root, place);
            if (!Directory.Exists(folder) || Files.IsLink(folder)) continue;
            try
            {
                foreach (var file in new DirectoryInfo(folder).GetFiles("*", Everything))
                    if (!file.Attributes.HasFlag(FileAttributes.ReparsePoint) && OwnFiles.KindOf(place.Length == 0 ? [file.Name] : [place, file.Name], file.LastWriteTimeUtc, DateTime.UtcNow) is var kind && its.ContainsKey(kind)) its[kind] += SizeOf(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
        return its;
    }

    private static bool IsReplaced(string folder, string real)
    {
        try { using var held = Files.Hold(folder, real); return held is null; }
        // Emptying it says so.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// Goes on after a file that is in use, and stops at a folder that isn't what it was. A link is taken away, and what it leads to stays.
    private (long Freed, int Stayed, string? Replaced) Erase(string folder, string real)
    {
        var (freed, stayed, replaced) = (0L, 0, (string?)null);
        var (todo, folders) = (new Stack<(string Folder, string Real)>([(folder, real)]), new Stack<(string Folder, string Real)>());
        while (todo.TryPop(out var at))
        {
            Emptying?.Invoke(at.Folder);
            Try(() =>
            {
                using var held = Files.Hold(at.Folder, at.Real);
                if (held is null) { replaced = at.Folder; return; }
                foreach (var entry in new DirectoryInfo(at.Folder).GetFileSystemInfos("*", Everything))
                    if (entry is DirectoryInfo && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) todo.Push((entry.FullName, Path.Combine(at.Real, entry.Name)));
                    else Try(() =>
                    {
                        var size = entry is FileInfo file && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint) ? SizeOf(file) : 0;
                        if (entry.Attributes.HasFlag(FileAttributes.ReadOnly)) entry.Attributes &= ~FileAttributes.ReadOnly;
                        entry.Delete();
                        freed += size;
                    });
            });
            if (replaced is not null) return (freed, stayed, replaced);
            folders.Push(at);
        }
        // Those with something left in them stay, and were counted by that.
        foreach (var at in folders)
            if (!IsReplaced(at.Folder, at.Real)) try { Directory.Delete(at.Folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return (freed, stayed, null);

        void Try(Action action)
        {
            try { action(); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { stayed++; }
        }
    }

    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern bool SetThreadPriority(nint thread, int priority);
    [DllImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetCompressedFileSize(string file, out uint high);
}
