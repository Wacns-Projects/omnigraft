using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the person marked as harmless, in harmless.json beside accounts.json: only marks, from which nobody can tell the secret. Without this they would be found again each time.</summary>
public sealed class HarmlessSecrets(string root)
{
    internal const string FileName = "harmless.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, FileName);

    private sealed record Saved(string Key, IReadOnlyList<string> Marks);

    /// The marks change with the key, so every search has to begin with this. Nothing is written before something is marked.
    public SecretMarks Load() { lock (gate) return Read(); }

    /// The mark is one of a search that began with these. Hands back all of them after the change.
    public SecretMarks Change(SecretMarks from, string mark, bool harmless)
    {
        lock (gate)
        {
            var now = Read();
            // The first one brings the key of its search with it. Another key can only come from another window or command, whose marks mean nothing here.
            if (now.Harmless.Count > 0 && !now.Key.AsSpan().SequenceEqual(from.Key)) throw new GraftException(Phrase.Of("Harmless marks were changed elsewhere meanwhile. Look again, then mark it."));
            var next = new SecretMarks(from.Key, now.Harmless).With(mark, harmless);
            try
            {
                Files.WriteAtomic(Place, JsonSerializer.Serialize(new Saved(Convert.ToBase64String(ProtectedData.Protect(from.Key, null, DataProtectionScope.CurrentUser)), [.. next.Harmless.Order(StringComparer.Ordinal)]), Json));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"{Phrase.Of("The mark couldn't be saved.")} {e.Message}"); }
            return next;
        }
    }

    private SecretMarks Read()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(Files.Retry(() => File.ReadAllText(Place, new UTF8Encoding(false, throwOnInvalidBytes: true))), Json);
            if (saved is not { Key: not null, Marks: not null } || saved.Marks.Any(m => m is null)) throw new JsonException();
            return new(ProtectedData.Unprotect(Convert.FromBase64String(saved.Key), null, DataProtectionScope.CurrentUser), saved.Marks.ToHashSet());
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return SecretMarks.New(); }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or FormatException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can't be read on this PC, so what you marked as harmless isn't known. Move it aside to begin anew."));
        }
    }
}
