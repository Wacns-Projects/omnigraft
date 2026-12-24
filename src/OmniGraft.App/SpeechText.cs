using System.Text;
using System.Text.RegularExpressions;

namespace OmniGraft.App;

/// <summary>What is done to sound before it is read, and to the words before they are typed.</summary>
internal static partial class SpeechText
{
    public const int Rate = 16_000;
    /// Decibels below the loudest possible. Speech is far above it, also when it is soft.
    internal const double Quiet = -55;

    /// Whether less than a fifth of a second is loud enough for speech. Whisper can make up words from silence, or from the click of a key.
    /// The end doesn't count, because the key is let go there.
    public static bool IsSilent(ReadOnlySpan<float> samples)
    {
        const int piece = Rate / 20, end = Rate / 10, needed = 4;
        var loud = 0;
        for (var at = 0; at + piece <= samples.Length - end; at += piece)
        {
            double sum = 0;
            foreach (var s in samples.Slice(at, piece)) sum += s * s;
            if (10 * Math.Log10(sum / piece + 1e-12) > Quiet && ++loud == needed) return false;
        }
        return true;
    }

    /// Whisper reads 30 seconds at a time. When it goes on by itself in a longer recording, it repeats sentences and makes some up, so this cuts
    /// the sound at the quietest moment before that.
    public static IEnumerable<(int Start, int Length)> Parts(float[] samples)
    {
        const int most = 28 * Rate, least = 15 * Rate, moment = Rate / 5, step = Rate / 20;
        var start = 0;
        for (; samples.Length - start > most;)
        {
            var (quietest, cut) = (double.MaxValue, most);
            for (var at = least; at + moment <= most; at += step)
            {
                double sum = 0;
                foreach (var s in samples.AsSpan(start + at, moment)) sum += s * s;
                if (sum < quietest) (quietest, cut) = (sum, at + moment / 2);
            }
            yield return (start, cut);
            start += cut;
        }
        yield return (start, samples.Length - start);
    }

    /// One line that is safe to type: a line break would send a message or run a command. Notes such as [Music] or (wind blowing) aren't words,
    /// but round brackets can also hold what was said, so among words only known sounds are taken out of them.
    public static string Clean(string text)
    {
        text = Notes().Replace(text, " ");
        if (!InBrackets().Replace(text, " ").Any(char.IsLetterOrDigit)) return "";
        var clean = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) { if (clean.Length > 0 && clean[^1] != ' ') clean.Append(' '); }
            else if (!char.IsControl(c)) clean.Append(c);
        }
        text = clean.ToString().Trim();
        return text.Any(char.IsLetterOrDigit) ? text : "";
    }

    /// The last note may be cut off, as in [BLANK_AUDIO.
    [GeneratedRegex(@"\[[^\]]*\]|\[[A-Z_]+\s*$|^\s*\[\w*\s*$|♪[^♪]*♪|[♪♫♬]+|[(（]\s*(?:" + Sounds + @")\s*[)）]")]
    private static partial Regex Notes();
    private const string Sounds = "(?i:(?:(?:soft|gentle|upbeat|dramatic|quiet|loud|background|audience|crowd) )?(?:laughs?|laughing|laughter|chuckles?|chuckling|giggles|giggling|music|music playing|applause|clapping|cheering"
        + "|coughs?|coughing|sighs?|sighing|sneezes|sneezing|sniffs|breathing|silence|inaudible|static|beep|beeping|buzzing|clicking|typing|footsteps|humming|singing)"
        + "|speaking (?:in )?(?:a )?foreign language|water running|engine running|wind blowing|bells? ringing|phone ringing|birds chirping|dog barking|door (?:opens|closes|slams|creaks))|笑|音楽|音乐|拍手|掌声";

    [GeneratedRegex(@"\([^)]*\)|（[^）]*）")]
    private static partial Regex InBrackets();

    /// The next part to type, without cutting a sign of two units in half.
    public static string Piece(string text, int at, int most)
    {
        var length = Math.Min(most, text.Length - at);
        if (length > 1 && at + length < text.Length && char.IsHighSurrogate(text[at + length - 1])) length--;
        return text.Substring(at, length);
    }

    /// So that the next words don't stick to these.
    public static string After(string language) => language is "zh" or "ja" or "th" ? "" : " ";
}
