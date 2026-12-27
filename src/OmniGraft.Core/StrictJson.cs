using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Reads JSON that can come from anyone: with a limit, and nothing in it that two programs could take differently.</summary>
internal static class StrictJson
{
    /// What the methods here throw when a file isn't what it should be. Their messages can hold parts of it, so they are never shown.
    public static bool IsDamage(Exception e) => e is JsonException or FormatException or InvalidOperationException or DecoderFallbackException or CryptographicException;

    /// Waits up to two seconds for a file that another program holds, unless told not to.
    public static JsonElement Read(string file, int longest, bool waits = true)
    {
        FileStream Open() => new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var stream = waits ? Files.Retry(Open) : Open();
        // Not by the length it says it has.
        var bytes = new byte[longest + 1];
        var length = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > longest) throw new FormatException();
        try { return Parse(bytes.AsSpan(0, length)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static JsonElement Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[3..];
        // Windows PowerShell saves as something else, and a parser could take half of it.
        new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(bytes);
        using var document = JsonDocument.Parse(bytes.ToArray(), new() { MaxDepth = 16, AllowDuplicateProperties = false });
        return document.RootElement.Clone();
    }
}
