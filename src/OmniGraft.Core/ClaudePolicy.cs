using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>Where Windows keeps what an organisation sets for Claude. Behind this, so that nothing but the real program ever reaches the real one.</summary>
public interface IClaudePolicy
{
    /// The names there, also those of folders below it, with their values. Null when there is no such place.
    IReadOnlyDictionary<string, object?>? OfPc();
    IReadOnlyDictionary<string, object?>? OfPerson();
    /// Where that of the person is, for a program that runs as an administrator, who can be somebody else.
    string PlaceOfPerson { get; }
    /// Runs a script as an administrator. Windows asks for that. Hands back what the script ended with, or null when the person said no.
    Task<int?> RunAsAdministratorAsync(string script);
}

/// <summary>https://support.claude.com/en/articles/12622667-enterprise-configuration-for-claude-desktop. Windows lets only an administrator write there, also for the person's own part.</summary>
public sealed class ClaudePolicy : IClaudePolicy
{
    private const string Place = @"SOFTWARE\Policies\Claude";

    private ClaudePolicy() { }

    /// Null for a copy with a folder of its own, such as for a trial. It must not change how the person's Claude works.
    internal static IClaudePolicy? For(string? ownFolder) => ownFolder is null or "" ? new ClaudePolicy() : null;
    public static IClaudePolicy? OfThisPerson() => For(Environment.GetEnvironmentVariable("OMNIGRAFT_HOME"));

    public IReadOnlyDictionary<string, object?>? OfPc() => In(Registry.LocalMachine);
    public IReadOnlyDictionary<string, object?>? OfPerson() => In(Registry.CurrentUser);

    private static Dictionary<string, object?>? In(RegistryKey hive)
    {
        using var key = hive.OpenSubKey(Place);
        return key?.GetValueNames().Select(n => (Name: n, Value: key.GetValue(n))).Concat(key.GetSubKeyNames().Select(n => (Name: n + @"\", Value: (object?)null))).ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);
    }

    public string PlaceOfPerson
    {
        get
        {
            using var person = WindowsIdentity.GetCurrent();
            return $@"Registry::HKEY_USERS\{person.User!.Value}\{Place}";
        }
    }

    public async Task<int?> RunAsAdministratorAsync(string script)
    {
        const int cancelled = 1223;
        try
        {
            // By its whole path, so that no other program of that name gets these rights.
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), $"-NoProfile -NonInteractive -Command \"{script}\"")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory,
            });
            if (process is null) return -1;
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == cancelled) { return null; }
    }
}
