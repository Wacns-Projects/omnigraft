using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Programs that the person chose instead of those OmniGraft finds by itself, in chosen-programs.json: the command of an app, the app, or the folder its command uses for the usual account.
/// One that is gone counts as not chosen, so that its removal stops nothing.</summary>
public sealed class ChosenPrograms(string root)
{
    public const string FileName = "chosen-programs.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private string Place => Path.Combine(root, FileName);
    private static ChosenPrograms Here => new(AccountStore.DefaultRoot);

    /// The apps for Windows that can be somewhere else. ChatGPT comes only from the Microsoft Store.
    public static readonly IReadOnlyList<Provider> Apps = [Provider.Claude, Provider.Antigravity];

    internal static string? CommandOf(Provider app) => Here.Command(app) is { } file ? Runs(app, file) : null;
    internal static string? AppOf(Provider app) => Here.App(app);

    /// The file as it was chosen, or null when none was, or it is gone.
    public string? Command(Provider app) => Read().GetValueOrDefault(Providers.Key(app)) is { } file && File.Exists(file) ? file : null;
    public string? App(Provider app) => Read().GetValueOrDefault(Providers.Key(app) + "-app") is { } file && File.Exists(file) ? file : null;

    /// Where the settings of the usual account are now, whoever says so.
    public static string FolderInUse(Provider app) => TokenRecords.Home(Account.Default(app));
    internal static string? HomeOf(Provider app) => Here.Home(app);
    internal static string? HomeOf(string variable) => Enum.GetValues<Provider>().Where(p => AppParts.HomeVariable(p) == variable).Select(HomeOf).FirstOrDefault();

    /// The folder with the settings of the usual account, or null while the app's own is used.
    public string? Home(Provider app) => Read().GetValueOrDefault(Providers.Key(app) + "-home") is { } folder && Directory.Exists(folder) ? folder : null;

    public void ChooseHome(Provider app, string? folder, IEnumerable<Account> accounts)
    {
        if (folder is not null)
        {
            if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) throw new GraftException(Phrase.Of("There is no such folder now."));
            if (TokenPlaces.UserOf(folder, accounts.Where(a => !a.IsDefault)) is { } user) throw new GraftException(Phrase.Of($"This folder is one of {Providers.Label(user.Provider)} ({user.Name}), which is in the list already."));
            if (Files.IsInside(folder, root) || Files.Same(folder, root)) throw new GraftException(Phrase.Of("OmniGraft keeps its own files there, so this folder can’t be used."));
            if (AppFolders.Look(app, folder).IsProfile) throw new GraftException(Phrase.Of("This folder is of the app’s window. Choose the one of its command."));
        }
        Set(Providers.Key(app) + "-home", folder);
    }

    /// Null for the usual one again.
    public void ChooseCommand(Provider app, string? file)
    {
        if (file is not null && Runs(app, file) is null) throw new GraftException(Phrase.Of($"This isn’t the command of {Core.Apps.ProgramName(app)}. Choose its {Core.Apps.CliName(app)}.exe, or the {Core.Apps.CliName(app)}.cmd of npm."));
        Set(Providers.Key(app), file);
    }

    public void ChooseApp(Provider app, string? file)
    {
        // An open window is known by the name of its program.
        if (file is not null && (!File.Exists(file) || !Path.IsPathFullyQualified(file) || !Path.GetFileName(file).Equals(ExeOf(app), StringComparison.OrdinalIgnoreCase)))
            throw new GraftException(Phrase.Of($"This isn’t the {Providers.Label(app)} app. Choose its {ExeOf(app)}."));
        // Both are called claude.exe.
        if (file is not null && Commands.IsConsoleProgram(file)) throw new GraftException(Phrase.Of("This is a command for a terminal, not the app."));
        Set(Providers.Key(app) + "-app", file);
    }

    public static string ExeOf(Provider app) => app == Provider.Claude ? "claude.exe" : "Antigravity.exe";

    /// What is started for a chosen file: the program itself, never the script of npm. Null when it isn't that command.
    private static string? Runs(Provider app, string file)
    {
        if (!Path.IsPathFullyQualified(file) || !File.Exists(file) || !Path.GetFileNameWithoutExtension(file).Equals(Core.Apps.CliName(app), StringComparison.OrdinalIgnoreCase)) return null;
        var folder = Path.GetDirectoryName(file)!;
        if (Path.GetExtension(file).Equals(".cmd", StringComparison.OrdinalIgnoreCase)) return app switch
        {
            Provider.Claude => Core.Apps.ClaudeOfNpm(folder), Provider.ChatGpt => Core.Apps.CodexOfNpm(folder, System.Runtime.InteropServices.RuntimeInformation.OSArchitecture),
            Provider.Kimi => KimiGrok.KimiOfNpm(folder), _ => null,
        };
        return Path.GetExtension(file).Equals(".exe", StringComparison.OrdinalIgnoreCase) && Core.Apps.IsOfficial(app, file) && Commands.IsConsoleProgram(Files.Real(file)) ? file : null;
    }

    private Dictionary<string, string> Read()
    {
        try { return Files.ReadIfThere(Place) is { } text ? JsonSerializer.Deserialize<Dictionary<string, string>>(text) ?? [] : []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return []; }
    }

    private void Set(string key, string? file)
    {
        var all = Read();
        if (file is null ? !all.Remove(key) : all.GetValueOrDefault(key) == file) return;
        if (file is not null) all[key] = file;
        if (all.Count == 0) { File.Delete(Place); return; }
        Directory.CreateDirectory(root);
        Files.WriteAtomic(Place, JsonSerializer.Serialize(all, Json));
    }
}
