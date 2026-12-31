namespace OmniGraft.Core;

/// <summary>The folder that is opened to show the files of an account.</summary>
public static class AccountFolder
{
    /// For an account of ours, the one with both its app and its commands in it.
    public static string Of(Account account) => account.IsDefault ? Usual(Space.UsualOf(account.Provider), Directory.Exists)
        : account.IsPersonsFolder ? account.HomeDir! : account.Imported ? account.DataDir! : Path.GetDirectoryName(account.DataDir!)!;

    /// An app has several places for its own account, which depend on how it was installed. Before the app was ever opened, only the commands may have one.
    internal static string Usual(Space.Usual usual, Func<string, bool> isThere) => usual.Data.Concat(usual.Homes).FirstOrDefault(isThere) ?? usual.Data.Concat(usual.Homes).First();
}
