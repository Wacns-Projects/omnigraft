using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OmniGraft.Core;

/// <summary>Something that was dictated: the words as they were meant to be typed, and for how many seconds the microphone listened.</summary>
public sealed record PastDictation(Guid Id, DateTimeOffset At, string Text, double Seconds)
{
    /// Null in a script that writes words without spaces, where nobody can count them by looking at the signs.
    [JsonIgnore]
    public int? Words => Text.EnumerateRunes().Any(IsWithoutSpaces) ? null : Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));

    /// Thai, Lao, Burmese, Khmer, Japanese and Chinese.
    public static bool IsWithoutSpaces(Rune sign) => sign.Value is >= 0x0E00 and <= 0x0EFF or >= 0x1000 and <= 0x109F or >= 0x1780 and <= 0x17FF or >= 0x3040 and <= 0x30FF or >= 0x3400 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF;
}

/// <summary>What the dictations in a list come to.</summary>
/// <param name="Words">Of those whose words can be counted. Null when there are none of these.</param>
/// <param name="PerMinute">Null when too little was said to tell.</param>
public sealed record DictationSum(int Count, int? Words, TimeSpan Spoken, int? PerMinute)
{
    public static DictationSum Of(IReadOnlyList<PastDictation> all)
    {
        var counted = all.Where(d => d.Words is not null).ToList();
        var (words, seconds) = (counted.Sum(d => d.Words!.Value), counted.Sum(d => d.Seconds));
        return new(all.Count, counted.Count > 0 ? words : null, TimeSpan.FromSeconds(all.Sum(d => d.Seconds)), seconds >= 5 && words > 0 ? (int)Math.Round(words * 60 / seconds) : null);
    }
}

/// <summary>Where past dictations are kept. Days is how long each may stay.</summary>
public interface IPastDictations
{
    /// The newest first, without those that are too old. Whole is false when a part couldn't be read, which costs only itself.
    (IReadOnlyList<PastDictation> Dictations, bool Whole) Load(DateTimeOffset now, int days);
    void Add(PastDictation dictation, DateTimeOffset now, int days);
    /// Deletes what is too old.
    void Trim(DateTimeOffset now, int days);
    /// Deletes these, and no others that have come since.
    void Remove(IReadOnlySet<Guid> ids);
}

/// <summary>The past dictations in dictations.jsonl beside accounts.json, with a line for each. There is no such file until the person wants them kept.</summary>
public sealed class PastDictations(string root) : IPastDictations
{
    public const string FileName = "dictations.jsonl";
    public const int Most = 1000;
    private readonly Lock gate = new();
    private string Place => Path.Combine(root, FileName);

    public (IReadOnlyList<PastDictation> Dictations, bool Whole) Load(DateTimeOffset now, int days)
    {
        lock (gate)
        {
            var (all, whole) = Read();
            return (all.Where(d => !IsOld(d, now, days)).Reverse().OrderByDescending(d => d.At).ToList(), whole);
        }
    }

    public void Add(PastDictation dictation, DateTimeOffset now, int days)
    {
        lock (gate)
        {
            // A file that is there and can't be opened throws, so it is never written over.
            Write([.. Read().All.Append(dictation).Where(d => !IsOld(d, now, days)).TakeLast(Most)]);
        }
    }

    public void Trim(DateTimeOffset now, int days)
    {
        lock (gate)
        {
            var (all, _) = Read();
            var kept = all.Where(d => !IsOld(d, now, days)).ToList();
            if (kept.Count < all.Count) Write(kept);
        }
    }

    public void Remove(IReadOnlySet<Guid> ids)
    {
        lock (gate) Write([.. Read().All.Where(d => !ids.Contains(d.Id))]);
    }

    /// One that a wrong clock dated into the future stays until the person deletes it or there are too many.
    public static bool IsOld(PastDictation dictation, DateTimeOffset now, int days) => now - dictation.At >= TimeSpan.FromDays(days);

    private void Write(IReadOnlyList<PastDictation> kept)
    {
        if (kept.Count > 0) { Files.WriteAtomic(Place, Encoding.UTF8.GetBytes(string.Concat(kept.Select(d => JsonSerializer.Serialize(d) + "\n"))), isPrivate: true); return; }
        try { Files.Retry(() => { File.Delete(Place); return true; }); }
        catch (DirectoryNotFoundException) { }
    }

    private (IReadOnlyList<PastDictation> All, bool Whole) Read()
    {
        string text;
        try { text = Files.Retry(() => File.ReadAllText(Place, Encoding.UTF8)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return ([], true); }
        var (all, whole) = (new List<PastDictation>(), true);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            PastDictation? one = null;
            try { one = JsonSerializer.Deserialize<PastDictation>(line); }
            catch (JsonException) { }
            if (one is { Text.Length: > 0, Seconds: >= 0 }) all.Add(one);
            else whole = false;
        }
        return (all, whole);
    }
}
