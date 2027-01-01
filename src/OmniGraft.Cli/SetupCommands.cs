using OmniGraft.Core;
using static Arguments;
using static Common;

/// <summary>OmniGraft itself: settings, updates, hooks, the commands of the apps and a check-up.</summary>
internal static class SetupCommands
{
    public static int ShowHelp()
    {
        Console.WriteLine(Help.Text);
        return 0;
    }

    public static int Hooks(Input input)
    {
        if (input.Words.Length > 0 && !input.Words[0].Equals("remove", StringComparison.OrdinalIgnoreCase)) throw new UsageError("Use: omnigraft hooks [remove]");
        var store = Store();
        var hooks = new HookFile(store, Environment.ProcessPath!, HookFile.InstanceOf(store.Root));
        if (input.Words.Length == 0)
        {
            var all = store.All().Where(a => a is { Provider: Provider.Claude or Provider.ChatGpt, LimitsOnly: false }).OrderBy(a => a.Provider != Provider.Claude).ToList();
            static string Said(HookLook look) => look.State switch
            {
                HookState.Off => "off", HookState.Elsewhere => "changed, or leads to another place", HookState.Unreadable => look.Problem ?? "can't be read",
                _ when look.AllOff => "on, but hooks are turned off",
                _ when look.Blocked is { } why => $"on, but: {why}",
                _ => look.Trust switch
                {
                    HookTrust.NeedsReview => "added, needs a review in Codex", HookTrust.SwitchedOff => "added, but switched off in Codex", HookTrust.TrustedInProfile => "on, only with a profile of Codex",
                    HookTrust.Unknown => "added, unknown whether Codex trusts it", _ => "on",
                } + (look.NeverAsks ? "; Codex is set to never ask" : ""),
            };
            WriteTable(["APP", "NAME", "ANSWERS IN OMNIGRAFT", "MESSAGES", "HELPER AGENTS", "FILE"], all.Select(a => new[] { a.Provider == Provider.ChatGpt ? "Codex" : "Claude Code", a.Name, Said(hooks.Look(a)), a.Provider == Provider.Claude ? Said(hooks.Look(a, HookKind.Say)) : "", Said(hooks.Look(a, HookKind.Hold)), HookFile.FileOf(a) }));
            return 0;
        }
        using var ends = HookListen.EndAll(Environment.ProcessPath!);
        List<string> followed = [];
        try { followed = store.All().Where(a => a is { Provider: Provider.ChatGpt, LimitsOnly: false } && hooks.Look(a).IsFollowed).Select(HookFile.FileOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
        // Then the entries are found by what was noted of them.
        catch (GraftException) { }
        var left = hooks.RemoveAll();
        Console.WriteLine(left.Count == 0 ? "No settings of Claude Code or Codex have an entry of this OmniGraft any more." : "The entry is still in these files:");
        foreach (var (file, problem) in left) Console.WriteLine($"  {file}: {problem}");
        foreach (var file in followed.Where(f => left.All(l => !l.File.Equals(f, StringComparison.OrdinalIgnoreCase)))) Console.WriteLine($"Codex will ask you to review an entry of your own in {file} again, because it was behind this one in the same group.");
        return left.Count == 0 ? 0 : 1;
    }

    public static int Settings(Input input)
    {
        var root = Store().Root;
        if (input.Words is [var name, var value])
        {
            if (input.Has("--json")) throw new UsageError($"--json only shows settings. Usage: {SettingsView.Usage}");
            return Say(SettingsView.Change(root, name, value, OwnVersion(), Asker(input.Has("--yes"), "change it")));
        }
        if (input.Has("--yes")) throw new UsageError($"--yes is for changing a setting. Usage: {SettingsView.Usage}");
        var own = SettingsFile.Look(root);
        if (input.Has("--json")) { WriteJson(SettingsView.Json(own, input.Words.FirstOrDefault())); return 0; }
        return Say(input.Words is [var one] ? SettingsView.Show(own, one) : SettingsView.List(own));
    }

    public static async Task<int> Update(Input input)
    {
        if (input.Words is [var word] && !word.Equals("install", StringComparison.OrdinalIgnoreCase)) throw new UsageError($"Usage: {UpdateView.Usage}");
        var install = input.Words.Length > 0;
        if (install && input.Has("--json") || !install && input.Has("--yes")) throw new UsageError($"Usage: {UpdateView.Usage}");
        Task<string?> Newest() => Releases.NewestAsync(Releases.WantsTests(Store().Root));
        if (input.Has("--json"))
        {
            var newest = await UpdateView.FindAsync(Newest);
            WriteJson(new { version = OwnVersion(), newest, isNewer = Releases.IsNewer(newest, OwnVersion()) });
            return 0;
        }
        return Say(await UpdateView.RunAsync(install, OwnVersion(), Newest, Asker(input.Has("--yes"), "install it"), ask => UpdateView.AskApp(Store().Root, ask)));
    }

    /// Only shows. In a terminal, the maker's own line does the rest.
    public static int ShowCommands(Input input)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var all = Enum.GetValues<Provider>().Select(p => (App: p, Copies: Commands.Find(p, path))).ToList();
        if (input.Has("--json"))
        {
            WriteJson(all.Select(a => new
            {
                app = Providers.Key(a.App), command = Apps.CliName(a.App), install = Commands.InstallLine(a.App), page = Commands.Page(a.App),
                copies = a.Copies.Select(c => new { file = c.File, version = c.Version, source = c.Source.ToString().ToLowerInvariant(), onPath = c.IsOnPath, windowsUses = c.WindowsUses, omnigraftUses = c.OmniGraftUses, update = c.UpdateLine, remove = c.RemoveLine }),
            }));
            return 0;
        }
        foreach (var (app, copies) in all)
        {
            var several = copies.Count(c => c.Source != CommandSource.App) > 1;
            Console.WriteLine($"{Apps.CliName(app)}: {(copies.Count == 0 ? AppParts.HasDesktop(app) ? "not installed" : $"command of {Apps.ProgramName(app)} not found" : several ? $"{copies.Count(c => c.Source != CommandSource.App)} copies" : "installed")}");
            if (copies.Count == 0 && WindowsApp.Find(app) is not null) Console.WriteLine($"  The {Providers.Label(app)} app for Windows was found, but OmniGraft can't open it as an account yet. Accounts here are of {Apps.ProgramName(app)}, which has its own sign-in.");
            if (copies.Count == 0) Console.WriteLine($"  Install:  {Commands.InstallLine(app)}\n  Page:     {Commands.Page(app)}");
            foreach (var copy in copies)
            {
                var source = copy.Source switch
                {
                    CommandSource.Maker => $"from {Commands.Maker(app)}'s installer", CommandSource.Npm => "from npm", CommandSource.WinGet => "from WinGet",
                    CommandSource.App => app == Provider.ChatGpt ? "part of the ChatGPT app, which updates it" : "part of an app from the Microsoft Store, which updates it",
                    _ => "installed in a way OmniGraft can't tell",
                };
                Console.WriteLine($"  {copy.File}");
                Console.WriteLine($"    {copy.Version ?? "version not known"}, {source}{(copy.WindowsUses ? ". This terminal uses it" : "")}{(copy is { OmniGraftUses: true, WindowsUses: false } ? ". OmniGraft uses it" : "")}");
                if (copy.UpdateLine is { } update) Console.WriteLine($"    Update:  {update}");
                if (several && copy.RemoveLine is { } remove) Console.WriteLine($"    Remove:  {remove.Replace("\r\n", "\n             ")}");
            }
            Console.WriteLine();
        }
        Console.WriteLine("The lines are for PowerShell. OmniGraft doesn't look whether a newer version is out.");
        return 0;
    }

    /// Only the line goes to the output, so that it can be piped. Where it belongs is for a person.
    public static int ShowCompletion(Input input)
    {
        var shell = input.Words[0].ToLowerInvariant();
        if (shell is "cmd") throw new UsageError("The Command Prompt can't complete the words of a command. PowerShell and Git Bash can.");
        if (shell is "pwsh") shell = TabCompletion.PowerShell;
        if (shell is not (TabCompletion.PowerShell or TabCompletion.Bash)) throw new UsageError($"Usage: {Completion.Usage}");
        Console.WriteLine(TabCompletion.Line(shell));
        if (Completion.IsSeen()) Console.Error.WriteLine(Completion.Where(shell));
        return 0;
    }

    public static int Doctor(bool names) => DoctorView.Write(Console.Out, Checkup.AppsNow, Store, FindLauncher, null, apps =>
    {
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var result = HealthCheck.RunAsync(HealthSources.OfThisPc(Store, p => apps.First(a => a.App == p)), failed: failures.Enqueue).GetAwaiter().GetResult();
        foreach (var e in failures) Log(new(LogEvent.CheckFailed, Error: e));
        Log(new(LogEvent.HealthChecked, Number: result.Of(HealthLevel.NeedsYou).Count));
        return result;
    }, names, Internet.Choice()) ? 0 : 1;
}
