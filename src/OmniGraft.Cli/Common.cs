using System.Reflection;
using System.Text.Json;
using OmniGraft.Core;
using static Arguments;

/// <summary>What the commands share: the list of accounts, questions to the person, and how answers are written.</summary>
internal static class Common
{
    public static AccountStore Store() => new(AccountStore.DefaultRoot) { UserPath = WindowsPath.OfThisPerson() };
    public static Account Chosen(Input input) => Store().Find(App(input.Words[0]), input.Words[1]);
    public static string Title(Account a) => $"{Providers.Label(a.Provider)} ({a.Name}{(a.IsPlace ? ", added folder" : "")})";
    public static string Command(string verb, Account a) => $"omnigraft {verb} {Providers.Key(a.Provider)} {a.Name}";

    public static int Say(IEnumerable<string> lines)
    {
        foreach (var line in lines) Console.WriteLine(line);
        return 0;
    }

    public static void WriteJson<T>(T value) =>
        Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

    public static void WriteTable(string[] header, IEnumerable<string[]> body)
    {
        foreach (var line in Table.Lines(header, body)) Console.WriteLine(line);
    }

    /// For what can be confirmed in advance with --yes.
    public static Func<string, bool> Asker(bool yes, string todo) => about =>
    {
        Console.WriteLine(about);
        if (yes) return true;
        if (Console.IsInputRedirected) throw new GraftException($"There is nobody here to confirm this, so nothing was changed. Add --yes to {todo} without asking.");
        Console.Write($"Type yes to {todo}: ");
        return Console.ReadLine()?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) == true;
    };

    public static bool Confirm()
    {
        if (Console.IsInputRedirected)
            throw new GraftException("There is nobody here to confirm this, so nothing was changed. Add --yes to delete without asking.");
        Console.Write("Type yes to delete: ");
        return Console.ReadLine()?.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase) == true;
    }

    public static string AskPassword()
    {
        Console.Write("Password of the file (it isn't shown): ");
        var typed = new System.Text.StringBuilder();
        for (; ; )
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return typed.ToString(); }
            if (key.Key == ConsoleKey.Backspace) { if (typed.Length > 0) typed.Length--; }
            else if (key.KeyChar >= ' ') typed.Append(key.KeyChar);
        }
    }

    public static string OwnVersion() => Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    // Released as OmniGraft.exe with this command in a "cli" folder below it. Windows
    // ignores case, so the name on disk is what tells the app from omnigraft.exe itself.
    public static string? FindLauncher()
    {
        var here = Files.Full(AppContext.BaseDirectory);
        return new[] { Path.GetDirectoryName(here), here }.OfType<string>()
            .SelectMany(folder => Directory.EnumerateFiles(folder, "OmniGraft.exe"))
            .FirstOrDefault(file => Path.GetFileName(file) == "OmniGraft.exe");
    }

    /// As much as the person chose in the window. A command makes no folder for it and waits only a moment.
    public static void Log(LogEntry entry)
    {
        try
        {
            var root = AccountStore.DefaultRoot;
            if (!Directory.Exists(root) || entry.Level > ProblemLog.DetailIn(root)) return;
            var log = new ProblemLog(root, "command");
            log.Add(entry);
            log.Flush(TimeSpan.FromSeconds(1));
        }
        // Whatever went wrong is told on screen either way.
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }
}
