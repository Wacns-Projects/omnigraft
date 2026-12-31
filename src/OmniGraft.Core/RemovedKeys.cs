using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace OmniGraft.Core;

/// <summary>The variables that Windows keeps for the person. Behind this, so that no test ever reaches the real ones.</summary>
public interface IUserVariables
{
    /// As it is saved, and whether Windows puts in the values of others. Null when there is none, or it is no text.
    (string Text, bool Expands)? Read(string name);
    /// Null takes it away.
    void Write(string name, (string Text, bool Expands)? value);
}

public sealed class WindowsVariables : IUserVariables
{
    private const string Place = "Environment";

    public (string Text, bool Expands)? Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Place);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string text ? (text, key.GetValueKind(name) == RegistryValueKind.ExpandString) : null;
    }

    public void Write(string name, (string Text, bool Expands)? value)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Place))
            if (value is { } its) key.SetValue(name, its.Text, its.Expands ? RegistryValueKind.ExpandString : RegistryValueKind.String);
            else key.DeleteValue(name, throwOnMissingValue: false);
        WindowsPath.TellPrograms();
    }
}

/// <summary>A key that was taken out of the person's variables, without its value.</summary>
public sealed record RemovedKey(string Name, DateTimeOffset At);

/// <summary>Takes keys that the health check found out of the person's Windows variables, and puts them back. Their values wait in removed-keys.json, encrypted for this Windows user.</summary>
public sealed class RemovedKeys(string root, IUserVariables variables)
{
    public const string FileName = "removed-keys.json";
    private sealed record Entry(string Name, DateTimeOffset At, string Secret, bool Expands);
    private static readonly Lock gate = new();
    private string Place => Path.Combine(root, FileName);

    /// Only those that the check knows, so that nothing else of the person's can ever be taken away.
    private static bool IsKnown(string name) => SavedKeys.OfClaude.Concat(SavedKeys.OfCodex).Concat(SavedKeys.OfKimi).Concat(SavedKeys.OfGrok).Contains(name);

    private List<Entry> Read()
    {
        try { return Files.ReadIfThere(Place) is { } text ? [.. (JsonSerializer.Deserialize<List<Entry?>>(text) ?? []).OfType<Entry>().Where(e => e is { Name: not null, Secret: not null } && IsKnown(e.Name))] : []; }
        // Never written over, as it can hold the only copy of a key.
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of($"{Path.Combine(root, FileName)} can’t be read. It holds the keys that were removed, so nothing was changed.")); }
    }

    private void Write(List<Entry> all) { if (all.Count > 0) Files.WriteAtomic(Place, JsonSerializer.Serialize(all)); else File.Delete(Place); }

    public IReadOnlyList<RemovedKey> All() { lock (gate) return [.. Read().OrderByDescending(e => e.At).Select(e => new RemovedKey(e.Name, e.At))]; }

    /// The value is saved and read back before the variable goes.
    public void Remove(IReadOnlyList<string> names, DateTimeOffset now)
    {
        lock (gate)
            foreach (var name in names.Where(IsKnown))
            {
                if (variables.Read(name) is not { } value) continue;
                var all = Read();
                // An older one with another value stays beside it, as this can be the only copy of it.
                all.RemoveAll(e => e.Name == name && (e.At == now || Holds(e, value.Text)));
                all.Add(new(name, now, Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Text), null, DataProtectionScope.CurrentUser)), value.Expands));
                Write(all);
                if (Open(Read().First(e => e.Name == name && e.At == now)) != value.Text) throw new GraftException(Phrase.Of($"{name} couldn’t be kept safe, so it was left as it is."));
                variables.Write(name, null);
            }
    }

    /// One that was saved anew meanwhile stays, as nobody chose between the two.
    public void PutBack(string name, DateTimeOffset at)
    {
        lock (gate)
        {
            var all = Read();
            if (all.FirstOrDefault(e => e.Name == name && e.At == at) is not { } its) throw new GraftException(Phrase.Of($"{name} isn’t among the removed keys any more."));
            if (variables.Read(name) is not null) throw new GraftException(Phrase.Of($"Windows has another {name} saved by now, so nothing was changed. Delete that one first."));
            variables.Write(name, (Open(its), its.Expands));
            all.Remove(its);
            Write(all);
        }
    }

    private static bool Holds(Entry entry, string value) { try { return Open(entry) == value; } catch (GraftException) { return false; } }

    private static string Open(Entry entry)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(entry.Secret), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { throw new GraftException(Phrase.Of($"{entry.Name} was encrypted for another Windows user, so it can’t be put back here.")); }
    }
}
