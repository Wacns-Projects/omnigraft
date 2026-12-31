using OmniGraft.Core;
using static Arguments;
using static Common;

/// <summary>Takes accounts to another PC or out of another tool.</summary>
internal static class MoveCommands
{
    public static int Import(Input input)
    {
        var isSwitcher = input.Words[0].Equals("codex-switcher", StringComparison.OrdinalIgnoreCase);
        var isTools = input.Words[0].Equals("other-tools", StringComparison.OrdinalIgnoreCase);
        if (!isSwitcher && !isTools && !input.Words[0].Equals("claude-graft", StringComparison.OrdinalIgnoreCase))
        {
            // 'export' adds the ending by itself, so it can be left out here too.
            var file = File.Exists(input.Words[0]) ? input.Words[0] : input.Words[0] + AccountFile.Ending;
            if (Directory.Exists(input.Words[0]) && !File.Exists(file)) throw new UsageError($"'{input.Words[0]}' is a folder. Name the file in it.");
            if (!File.Exists(file)) throw new UsageError($"There is no file '{input.Words[0]}'. Usage: omnigraft import claude-graft|codex-switcher|other-tools|<file>");
            if (input.Has("--with-logins")) throw new UsageError("A file brings the logins that are in it. Usage: omnigraft import <file> [--yes]");
            return ImportFile(file, input.Has("--yes"));
        }
        if (input.Has("--yes")) throw new UsageError("--yes is only for a file. Usage: omnigraft import claude-graft|codex-switcher|other-tools");
        if (isSwitcher) return ImportSwitcher(input.Has("--with-logins"));
        if (isTools) return ImportTools(input.Has("--with-logins"));
        if (input.Has("--with-logins"))
            throw new UsageError("Claude Graft profiles always keep their logins. Usage: omnigraft import claude-graft");
        var profiles = ClaudeGraft.Find();
        if (profiles.Count == 0)
        {
            Console.WriteLine("No Claude Graft profiles were found. A profile shows up here after it has been opened once.");
            return 0;
        }
        var store = Store();
        foreach (var profile in profiles)
        {
            var saved = store.Saved();
            if (saved.FirstOrDefault(a => a.DataDir is { } folder && Files.Same(folder, profile.DataDir)) is { } known)
            {
                Console.WriteLine($"Skipped '{profile.Name}': it is already here as {Title(known)}.");
                continue;
            }
            var name = ClaudeGraft.AccountName(profile.Name, saved.Where(a => a.Provider == Provider.Claude).Select(a => a.Name));
            Console.WriteLine($"Imported '{profile.Name}' as {Title(store.Import(Provider.Claude, name, profile.DataDir, profile.FromEmail))}.");
        }
        Console.WriteLine("Imported profiles stay where Claude Graft keeps them, and both tools can open them.");
        return 0;
    }

    public static int Export(Input input)
    {
        var (store, withLogins) = (Store(), input.Has("--with-logins"));
        if (input.Words.Length == 1 && Enum.GetValues<Provider>().Any(p => Providers.Key(p).Equals(input.Words[0], StringComparison.OrdinalIgnoreCase)))
            throw new UsageError($"The name of the file comes first. For the accounts of one app: omnigraft export <file> {input.Words[0].ToLowerInvariant()}");
        if (Path.GetFileName(input.Words[0]).Length == 0 || Directory.Exists(input.Words[0])) throw new UsageError($"'{input.Words[0]}' is a folder. Add a name for the file.");
        Provider? app = input.Words.Length > 1 ? App(input.Words[1]) : null;
        var accounts = input.Words.Length == 3 ? [store.Find(app!.Value, input.Words[2])]
            : store.All().Where(a => AccountFile.CanSave(a) && (app is null || a.Provider == app)).ToList();
        if (accounts.Count == 0) throw new GraftException("There are no accounts to export. The default ones belong to the apps: sign in to those on the other PC.");
        var file = input.Words[0].EndsWith(AccountFile.Ending, StringComparison.OrdinalIgnoreCase) ? input.Words[0] : input.Words[0] + AccountFile.Ending;
        var password = withLogins ? AccountFile.NewPassword() : null;
        var saved = AccountFile.Save(store, file, accounts, password, replace: false);
        Console.WriteLine($"Saved {(saved.Count == 1 ? "1 account" : $"{saved.Count} accounts")} in {Path.GetFullPath(file)}.");
        foreach (var (account, why) in saved.Without) Console.WriteLine($"{account.Name} went without its login: {why}");
        if (password is null)
        {
            Console.WriteLine("It has names, tags and notes, which anyone who has it can read. On the other PC, sign in once to each.");
            return 0;
        }
        Console.WriteLine($"Password: {password}");
        Console.WriteLine("Write it down: OmniGraft doesn't keep it, and without it the file can't be opened.");
        if (saved.Logins.Count > 0 || saved.Without.Count == 0) Console.WriteLine(saved.Logins.Count == 0 ? "None of these accounts has a login that can go along."
            : $"Holds the login of {string.Join(", ", saved.Logins.Select(a => a.Name))}. A login works in one place only: import it on the other PC, and don't use or sign out of "
                + $"{(saved.Logins.Count == 1 ? "that account" : "those accounts")} here any more. Their limits aren't checked here from now on.");
        return 0;
    }

    public static int ImportFile(string file, bool yes)
    {
        var store = Store();
        IReadOnlyList<AccountOffer> offers;
        try { offers = AccountFile.Look(store, file); }
        catch (PasswordNeeded)
        {
            if (Console.IsInputRedirected) throw new GraftException("This file has a password, which has to be typed in a terminal. Or import it in OmniGraft's window, under Settings.");
            offers = AccountFile.Look(store, file, AskPassword());
        }
        WriteTable(["App", "Name", "Login", "About"], offers.Select(o => new[]
        {
            Providers.Label(o.App), o.Name, o.Kind == OfferKind.Known ? "" : o.HasLogin ? "in the file" : "sign in once",
            string.Join(". ", new[] { o.Remark, o.Email is { } email ? $"The file says it is {email}" : "", o.Note ?? "" }.Where(t => t.Length > 0)),
        }));
        // Those that only may be the same account as another are left to the window, where each can be ticked, unless the file has nothing else.
        var chosen = offers.Where(o => o.Kind != OfferKind.Known && (o.Suggested || offers.Count == 1 && !o.IsGuess)).ToList();
        if (chosen.Count == 0)
        {
            Console.WriteLine(offers.All(o => o.Kind == OfferKind.Known) ? "Everything in this file is here already." : "Nothing was changed. Import this in OmniGraft's window, under Settings, where you can choose each.");
            return 0;
        }
        var hasLogin = chosen.Any(o => o.HasLogin);
        var left = offers.Where(o => o.Kind != OfferKind.Known && !chosen.Contains(o)).ToList();
        if (left.Count > 0) Console.WriteLine($"Left out, because it may be an account that is here already: {string.Join(", ", left.Select(o => o.Name))}. You can choose it in OmniGraft's window, under Settings.");
        if (hasLogin) Console.WriteLine("Whoever owns a login sees what is done with it. Import only your own accounts, from files you made.");
        if (!yes)
        {
            if (Console.IsInputRedirected) throw new GraftException("There is nobody here to confirm this, so nothing was changed. Add --yes to import without asking.");
            Console.Write($"Type yes to import {string.Join(", ", chosen.Select(o => o.Name))}: ");
            if (Console.ReadLine()?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) != true) { Console.WriteLine("Nothing was changed."); return 1; }
        }
        foreach (var account in AccountFile.Add(store, chosen, onlyHere: false)) Console.WriteLine($"Added {Title(account)}.");
        if (chosen.Any(o => !o.HasLogin)) Console.WriteLine("Open each one without a login and sign in once.");
        if (hasLogin)
        {
            Console.WriteLine("A login works in one place only, so don't use it anywhere else any more. Once you have stopped, turn on checking its limits in OmniGraft's window, with Tags and note in the account's menu.");
            Console.WriteLine(left.Any(o => o.HasLogin) ? "Keep the file: it still has a login that wasn't imported." : "Now delete the file: it still holds the login, also in the Recycle Bin and in backups.");
        }
        return 0;
    }

    public static int ImportSwitcher(bool withLogins)
    {
        var logins = CodexSwitcher.Find();
        if (logins.Count == 0)
        {
            Console.WriteLine("Codex Account Switcher has no accounts besides the active ones, which are the default accounts here.");
            return 0;
        }
        if (withLogins && CodexSwitcher.IsRunning())
            throw new GraftException("Codex Account Switcher is running. Quit it from its icon near the clock, then try again.");
        return Bring(logins, withLogins, "Codex Account Switcher");
    }

    private static int ImportTools(bool withLogins)
    {
        var found = AccountTools.Find(Store().All());
        if (found.Count > 0) return Bring([.. found.Select(f => f.Login)], withLogins, string.Join(" or ", found.Select(f => f.Tool).Distinct()));
        Console.WriteLine("None of codex-auth, caam, claude-swap, codex-switcher, CC Switch and Cockpit Tools has accounts here that OmniGraft lacks. The one a tool uses now is the default account here.");
        return 0;
    }

    private static int Bring(IReadOnlyList<CodexSwitcher.Login> logins, bool withLogins, string tool)
    {
        var store = Store();
        var failed = false;
        foreach (var login in logins)
        {
            var saved = store.Saved();
            var account = saved.FirstOrDefault(a => a.Source == login.Source);
            if (account is not null) Console.WriteLine($"'{login.Name}' is already here as {Title(account)}.");
            else
            {
                var name = ClaudeGraft.AccountName(login.Name, saved.Where(a => a.Provider == login.Provider).Select(a => a.Name));
                account = store.Add(login.Provider, name, login.Source, login.FromEmail);
                Console.WriteLine($"Added '{login.Name}' as {Title(account)}.");
            }
            if (!withLogins) continue;
            if (login.File is null) { Console.WriteLine("  Its login can't be brought. Open the account and sign in once."); continue; }
            try
            {
                CodexSwitcher.BringLogin(login, account, store);
                Console.WriteLine("  Brought its login.");
            }
            catch (GraftException e) { failed = true; Console.Error.WriteLine("  " + e.Message); }
        }
        Console.WriteLine(withLogins
            ? $"Don't use {tool} for these accounts any more: a login used by both tools can stop working."
            : "Open each one and sign in once, or run this again with --with-logins to bring the saved logins.");
        return failed ? 1 : 0;
    }

    // The list of commands in PowerShell keeps what was typed, and other programs can see it. It isn't repeated here either.
    public static void RefuseTypedPassword(string[] args)
    {
        if (args.Any(a => a.StartsWith("--pass", StringComparison.OrdinalIgnoreCase)))
            throw new UsageError("A password can't be typed as part of a command, because it would be kept. 'export' makes one, and 'import' asks for it.");
    }
}
