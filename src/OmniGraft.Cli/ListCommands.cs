using OmniGraft.Core;
using static Arguments;
using static Common;

/// <summary>Changes the list of accounts, and what belongs to one.</summary>
internal static class ListCommands
{
    public static int Add(Input input)
    {
        var account = Store().Add(App(input.Words[0]), input.Words[1]);
        Console.WriteLine($"Added {Title(account)}. Its files are in {Path.GetDirectoryName(account.HomeDir)}.");
        if (!AppParts.HasDesktop(account.Provider))
        {
            Console.WriteLine($"To sign in, run '{Command("login", account)}'. {KimiGrok.NoCopies}");
            return 0;
        }
        Console.WriteLine($"To sign in, run '{Command("open", account)}' and sign in there.");
        if (SignIn.Caution(account.Provider) is { } caution) Console.WriteLine(caution);
        if (account.Provider != Provider.Antigravity)
            Console.WriteLine($"To sign in to the {Apps.CliName(account.Provider)} command, run '{Command("login", account)}'.");
        return 0;
    }

    public static int Rename(Input input)
    {
        var was = Store().Find(App(input.Words[0]), input.Words[1]);
        var renamed = Store().Rename(App(input.Words[0]), input.Words[1], input.Words[2]);
        if (FindLauncher() is { } launcher) Shortcuts.Renamed(was, renamed, launcher);
        Console.WriteLine($"Renamed '{input.Words[1]}' to {Title(renamed)}.");
        Say(AccountCommands.AfterRename(Store(), renamed));
        return 0;
    }

    public static int Remove(Input input)
    {
        var account = Chosen(input);
        if (account.IsDefault) throw new GraftException("The default account belongs to the app itself and can't be removed.");
        var forGood = input.Has("--for-good");
        var delete = forGood || input.Has("--delete-data");
        if (account.LimitsOnly)
        {
            if (delete) account.RefuseIfOnlyRead();
            Store().Remove(account, deleteData: false);
            Console.WriteLine($"Removed {Title(account)} from the list. Its folder belongs to another tool and stays as it is: {account.HomeDir}");
            return 0;
        }
        if (account.IsPersonsFolder)
        {
            if (delete) throw new GraftException(Account.FolderStays);
            Store().Remove(account, deleteData: false);
            Console.WriteLine($"Removed {Title(account)} from the list. You made its folder yourself, and it stays as it is: {account.HomeDir}");
            return Say(AccountCommands.AfterRemove(Store(), account));
        }
        RefuseIfOpen(account);

        // An imported account's data folder still belongs to the tool that made it.
        var browser = OwnBrowser.Left(account);
        var hasBrowser = browser.Count > 0;
        string[] own = [.. account.Imported ? Array.Empty<string>() : [account.DataDir!], account.HomeDir!, .. browser];
        if (delete)
        {
            var what = $"the saved sign-in, {(hasBrowser ? "the web sign-in in its own browser, " : "")}settings, local history and kept copies of conversations of {Title(account)}";
            Console.WriteLine(forGood ? $"This deletes {what}, and can't be undone." : $"This puts {what} into the Recycle Bin. Whoever uses this PC as you can use the sign-in until you empty it.");
            if (forGood) Console.WriteLine("Conversations you deleted in OmniGraft before go to the Recycle Bin.");
            foreach (var folder in own) Console.WriteLine("  " + folder);
            if (!input.Has("--yes") && !Confirm())
            {
                Console.WriteLine("Nothing was changed.");
                return 1;
            }
            // It may have been opened while the question was on screen.
            RefuseIfOpen(account);
        }
        if (delete && !forGood)
            try { new AccountBin(Store()).Put(account); }
            catch (BinRefusedException e) { throw new GraftException($"{e.Message} Nothing was changed. To delete its files for good instead, add --for-good."); }
        else Store().Remove(account, delete);
        if (delete) new DeletedChats(Store().Root, new KeptChats(Store().Root)).ForgetAll(account, toBin: !forGood);

        Console.WriteLine($"Removed {Title(account)} from the list.");
        if (!delete)
        {
            Console.WriteLine($"Its files were kept, including any saved sign-in{(hasBrowser ? " and the live web sign-in in its own browser" : "")}:");
            foreach (var folder in own) Console.WriteLine("  " + folder);
        }
        else Console.WriteLine(forGood ? "Its files were deleted." : $"Its files are in the Recycle Bin. To bring it back from there, run '{Command("restore", account)}'.");
        Say(AccountCommands.AfterRemove(Store(), account));
        if (account.Imported) Console.WriteLine($"The app data still belongs to the tool it was imported from and was kept in {account.DataDir}.");
        return 0;
    }

    public static int Share(Input input)
    {
        var (shares, accounts) = (new ChatShares(Store().Root), Store().All());
        if (input.Words.Length == 0)
        {
            var told = new HashSet<Account>();
            foreach (var one in accounts)
                if (!told.Contains(one) && shares.With(one, accounts) is { Count: > 0 } others)
                {
                    Console.WriteLine(string.Join(", ", others.Prepend(one).Select(Title)));
                    told.UnionWith(others);
                }
            if (told.Count == 0) Console.WriteLine("No accounts share conversations.");
            return 0;
        }
        if (input.Words.Length == 1) throw new UsageError("Usage: omnigraft share [<app> <name> [<other>]]");
        var account = Store().Find(App(input.Words[0]), input.Words[1]);
        if (!ChatShares.CanShare(account)) throw new GraftException($"{Title(account)} can't share conversations.");
        if (input.Words.Length == 2 && shares.With(account, accounts).Count == 0) throw new GraftException($"{Title(account)} shares with no other account. Name one behind it.");
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        try { Console.WriteLine(input.Words.Length == 2 ? shares.Bring(account, accounts, stop.Token) : shares.Begin([account, Store().Find(account.Provider, input.Words[2])], accounts, stop.Token)); }
        catch (OperationCanceledException) { throw new GraftException("Stopped. What was copied stays, and the rest follows the next time."); }
        return 0;
    }

    public static int Unshare(Input input)
    {
        var (shares, accounts, account) = (new ChatShares(Store().Root), Store().All(), Store().Find(App(input.Words[0]), input.Words[1]));
        if (shares.With(account, accounts).Count == 0) throw new GraftException($"{Title(account)} shares with no other account.");
        var count = shares.End(account, accounts, input.Has("--keep"), default);
        Console.WriteLine($"{Title(account)} shares no more." + (count > 0 ? $" Conversations moved to Deleted: {count}. You can restore them in OmniGraft." : ""));
        return 0;
    }

    /// Without words it lists what could come back.
    public static int Restore(Input input)
    {
        var bin = new AccountBin(Store());
        var all = bin.All();
        if (input.Words.Length == 0)
        {
            if (all.Count == 0) Console.WriteLine("No removed account is in the Recycle Bin.");
            foreach (var one in all) Console.WriteLine($"{Command("restore", one.Account)}   removed {one.At.LocalDateTime:yyyy-MM-dd HH:mm}");
            return 0;
        }
        if (input.Words.Length != 2) throw new UsageError("Usage: omnigraft restore [<app> <removed>]");
        var app = App(input.Words[0]);
        var its = all.FirstOrDefault(b => b.Account.Provider == app && b.Account.Name.Equals(input.Words[1], StringComparison.OrdinalIgnoreCase))
            ?? throw new GraftException($"No removed account of {Providers.Label(app)} called '{input.Words[1]}' is in the Recycle Bin. To see which are, run 'omnigraft restore'.");
        Console.WriteLine($"{Title(bin.BringBack(its))} is back in the list with its files.");
        return 0;
    }

    public static void RefuseIfOpen(Account account)
    {
        if (Running.Find(account) is not null)
            throw new GraftException($"{Title(account)} is open. Quit it first, then remove it.");
    }

    public static int Shortcut(Input input)
    {
        var account = Chosen(input);
        account.RefuseIfOnlyRead();
        var launcher = FindLauncher() ?? throw new GraftException(
            "OmniGraft.exe, which the shortcut would open, isn't in the folder above this command or beside it. Install OmniGraft again to put it back.");
        Console.WriteLine($"Created {Shortcuts.Create(account, launcher)}.");
        return 0;
    }
}
