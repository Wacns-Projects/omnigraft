using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>Where an organisation puts settings for Claude Code on a PC: https://code.claude.com/docs/en/managed-settings.</summary>
internal static class ManagedSettings
{
    private const string Policies = @"SOFTWARE\Policies\ClaudeCode";

    /// The first needn't be there.
    public static IReadOnlyList<string> Files()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ClaudeCode");
        var more = Path.Combine(folder, "managed-settings.d");
        return [Path.Combine(folder, "managed-settings.json"), .. Directory.Exists(more) ? Directory.GetFiles(more, "*.json") : []];
    }

    public static bool AreInRegistry()
    {
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            using (var key = hive.OpenSubKey(Policies)) if (key is not null) return true;
        return false;
    }

    /// The files, and the texts in the registry. Claude Code takes that of the user only when there is nothing else.
    public static (IReadOnlyList<string> Files, IReadOnlyList<string> Texts) Now()
    {
        var files = Files();
        if (In(Registry.LocalMachine) is { } forAll) return (files, [forAll]);
        return (files, !files.Any(File.Exists) && In(Registry.CurrentUser) is { } own ? [own] : []);
    }

    private static string? In(RegistryKey hive)
    {
        using var key = hive.OpenSubKey(Policies);
        return key?.GetValue("Settings") as string;
    }
}
