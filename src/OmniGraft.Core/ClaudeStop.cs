using System.Security;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Whether Claude updates itself, as far as its documented setting says. Stopped was set here. Overruled was set here too, but the PC has settings of its own, which count instead.
/// Managed was set by an organisation or by another program, and is left alone.</summary>
public enum ClaudeStopState { Updates, Stopped, Overruled, Managed }

/// <summary>Keeps Claude from updating itself with the setting that its maker documents for organisations, disableAutoUpdates, and takes that away again.
/// Nothing is ever written where somebody else has set anything for Claude.</summary>
public sealed class ClaudeStop(IClaudePolicy policy, string root)
{
    public const string FileName = "claude-updates.json", Value = "disableAutoUpdates";
    /// What was there before, so that taking it away leaves just that. Kept on this PC only.
    private sealed record Made(bool MadePlace);

    private readonly string file = Path.Combine(root, FileName);

    public ClaudeStopState Look()
    {
        try
        {
            var (pc, person) = (policy.OfPc() is { Count: > 0 }, policy.OfPerson());
            return ReadMade() is not null && IsSet(person) ? pc ? ClaudeStopState.Overruled : ClaudeStopState.Stopped
                : pc || person is { Count: > 0 } ? ClaudeStopState.Managed : ClaudeStopState.Updates;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException) { throw new GraftException(Phrase.Of("Windows didn’t let OmniGraft read the settings of Claude.")); }
    }

    /// False when the person said no to Windows.
    public async Task<bool> StopAsync()
    {
        if (Look() != ClaudeStopState.Updates) throw new GraftException(Phrase.Of("Something else has settings for Claude there, so nothing was changed."));
        // First, so that it can always be told whose it is.
        Files.WriteAtomic(file, JsonSerializer.SerializeToUtf8Bytes(new Made(policy.OfPerson() is null)));
        try
        {
            var code = await policy.RunAsAdministratorAsync(StopScript(policy.PlaceOfPerson));
            // It wrote nothing then, so what may be there now is somebody else's.
            if (code is not 0) File.Delete(file);
            if (code is null) return false;
        }
        finally { Settle(); }
        return Look() is ClaudeStopState.Stopped or ClaudeStopState.Overruled ? true
            : throw new GraftException(Phrase.Of("Windows didn’t take the setting. Nothing was changed. On a PC of an organisation, ask its administrator."));
    }

    public async Task<bool> UndoAsync()
    {
        if (Look() is not (ClaudeStopState.Stopped or ClaudeStopState.Overruled)) throw new GraftException(Phrase.Of("The setting isn’t there any more, or something else has changed it. Nothing was changed."));
        try { if (await policy.RunAsAdministratorAsync(UndoScript(policy.PlaceOfPerson, ReadMade()!.MadePlace)) is null) return false; }
        finally { Settle(); }
        return Look() is not (ClaudeStopState.Stopped or ClaudeStopState.Overruled) ? true : throw new GraftException(Phrase.Of("The setting is still there. Try again, or ask the administrator of this PC."));
    }

    /// Without the setting there is nothing to remember. One that somebody makes later is theirs.
    private void Settle()
    {
        try { if (!IsSet(policy.OfPerson())) File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
    }

    private static bool IsSet(IReadOnlyDictionary<string, object?>? there) => there is not null && there.TryGetValue(Value, out var its) && its is 1;

    private Made? ReadMade()
    {
        try { return JsonSerializer.Deserialize<Made>(File.ReadAllBytes(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // With single quotes only, as they stand between double ones. Each looks once more itself, as time can pass until the person has answered Windows.
    internal static string StopScript(string place) =>
        $"$k='{place}'; if (Test-Path $k) {{ $i=Get-Item $k; if ($i.ValueCount + $i.SubKeyCount -gt 0) {{ exit 3 }} }} else {{ New-Item $k -ErrorAction Stop | Out-Null }}; New-ItemProperty $k -Name {Value} -PropertyType DWord -Value 1 -ErrorAction Stop | Out-Null";

    internal static string UndoScript(string place, bool madePlace) =>
        $"$k='{place}'; if (Test-Path $k) {{ if ((Get-ItemProperty $k).{Value} -eq 1) {{ Remove-ItemProperty $k -Name {Value} -ErrorAction Stop }}"
        + (madePlace ? "; $i=Get-Item $k; if ($i.ValueCount + $i.SubKeyCount -eq 0) { Remove-Item $k -ErrorAction Stop }" : "") + " }";
}
