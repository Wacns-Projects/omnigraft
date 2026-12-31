using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>How the windows of OmniGraft are unlocked, in lock.json: with a password, with Windows Hello, or either. It keeps others from looking at the open PC.
/// It protects no files, so deleting lock.json is the way in for whoever forgot the password.</summary>
/// <param name="Minutes">Without use, after which it locks by itself, or 0 for only when it starts.</param>
public sealed record AppLock(bool Hello, string? Salt, string? Hash, int Minutes)
{
    public const string FileName = "lock.json";
    public const int LeastSigns = 4;
    private const int Rounds = 600_000;
    public static readonly AppLock None = new(false, null, null, 0);

    public bool HasPassword => Salt is not null && Hash is not null;
    public bool IsOn => Hello || HasPassword;

    public static string? Problem(string password) => password.Length >= LeastSigns ? null : Phrase.Count(LeastSigns, $"The password needs at least 1 character.", $"The password needs at least {LeastSigns:count} characters.");

    public AppLock WithPassword(string? password)
    {
        if (password is null) return this with { Salt = null, Hash = null };
        var salt = RandomNumberGenerator.GetBytes(16);
        return this with { Salt = Convert.ToBase64String(salt), Hash = Convert.ToBase64String(Made(password, salt)) };
    }

    public bool Fits(string password)
    {
        if (!HasPassword) return false;
        try { return CryptographicOperations.FixedTimeEquals(Made(password, Convert.FromBase64String(Salt!)), Convert.FromBase64String(Hash!)); }
        catch (FormatException) { return false; }
    }

    private static byte[] Made(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC)), salt, Rounds, HashAlgorithmName.SHA256, 32);

    /// A damaged file locks nobody out, as a deleted one doesn't either.
    public static AppLock Read(string root)
    {
        try { return JsonSerializer.Deserialize<AppLock>(Files.Retry(() => File.ReadAllText(Path.Combine(root, FileName)))) ?? None; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return None; }
    }

    public void Save(string root)
    {
        var file = Path.Combine(root, FileName);
        if (IsOn) Files.WriteAtomic(file, JsonSerializer.SerializeToUtf8Bytes(this), isPrivate: true);
        else if (File.Exists(file)) Files.Retry(() => { File.Delete(file); return true; });
    }
}
