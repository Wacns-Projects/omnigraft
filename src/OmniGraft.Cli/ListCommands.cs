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
        var renamed = Store().Rename(App(input.Words[0]), input.Words[1], input.Words[2]);
        Console.WriteLine($"Renamed '{input.Words[1]}' to {Title(renamed)}.");
        Say(AccountCommands.AfterRename(Store(), renamed));
        if (!renamed.LimitsOnly) Console.WriteLine($"A desktop shortcut with the old name no longer works. To make a new one, run '{Command("shortcut", renamed)}'.");
        return 0;
    }

    public static int Remove(Input input)
    {
        var account = Chosen(input);
        if (account.IsDefault) throw new GraftException("The default account belongs to the app itself and can't be removed.");
        var delete = input.Has("--delete-data");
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
            Console.WriteLine($"This deletes the saved sign-in, {(hasBrowser ? "the web sign-in in its own browser, " : "")}settings, local history and kept copies of conversations of {Title(account)}, and can't be undone.");
            Console.WriteLine("Conversations you deleted in OmniGraft before go to the Recycle Bin.");
            foreach (var folder in own) Console.WriteLine("  " + folder);
            if (!input.Has("--yes") && !Confirm())
            {
                Console.WriteLine("Nothing was changed.");
                return 1;
            }
            // It may have been opened while the question was on screen.
            RefuseIfOpen(account);
        }
        Store().Remove(account, delete);
        if (delete) new DeletedChats(Store().Root, new KeptChats(Store().Root)).ForgetAll(account);

        Console.WriteLine($"Removed {Title(account)} from the list.");
        if (!delete)
        {
            Console.WriteLine($"Its files were kept, including any saved sign-in{(hasBrowser ? " and the live web sign-in in its own browser" : "")}:");
            foreach (var folder in own) Console.WriteLine("  " + folder);
        }
        else Console.WriteLine("Its files were deleted.");
        Say(AccountCommands.AfterRemove(Store(), account));
        if (account.Imported) Console.WriteLine($"The app data still belongs to the tool it was imported from and was kept in {account.DataDir}.");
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
