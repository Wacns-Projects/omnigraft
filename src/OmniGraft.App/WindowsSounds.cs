using System.IO;
using Microsoft.Win32;

namespace OmniGraft.App;

/// <summary>The sounds that come with Windows, by file name. A choice of one is never a path.</summary>
internal static class WindowsSounds
{
    /// Stands for the person's own file, whose path is a setting of its own.
    public const string Own = "own";
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
    private static readonly (string File, string Name)[] All =
    [
        ("Windows Notify Calendar.wav", "Calendar"), ("Windows Notify Email.wav", "Email"), ("Windows Notify Messaging.wav", "Message"),
        ("Windows Ding.wav", "Ding"), ("Windows Exclamation.wav", "Exclamation"), ("chimes.wav", "Chimes"), ("chord.wav", "Chord"), ("tada.wav", "Tada"),
        ("Alarm01.wav", "Alarm"), ("Ring01.wav", "Ring"),
    ];

    public static bool IsKnown(string sound) => sound is "" or Settings.Silent or Own || All.Any(s => s.File == sound);

    /// Those that this Windows has, and the chosen one.
    public static IReadOnlyList<Choice<string>> Choices(string chosen) =>
    [
        new("", "Windows’ notification sound"), new(Settings.Silent, "None"),
        .. All.Where(s => s.File == chosen || File.Exists(Path.Combine(Folder, s.File))).Select(s => new Choice<string>(s.File, s.Name)),
    ];

    /// As Sounds takes it.
    public static string PathOf(string sound) => sound is "" or Settings.Silent ? sound : Path.Combine(Folder, sound);

    /// To hear a choice without a notification. The usual sound is the one chosen in Windows, and "" when that is none.
    public static string ToTry(string sound)
    {
        if (sound.Length > 0) return PathOf(sound);
        using var key = Registry.CurrentUser.OpenSubKey(@"AppEvents\Schemes\Apps\.Default\Notification.Default\.Current");
        return key?.GetValue(null) as string is { Length: > 0 } file ? file : Settings.Silent;
    }
}

/// <summary>One line of a list in Settings. A screen reader says what ToString gives.</summary>
internal sealed record Choice<T>(T Key, string Value)
{
    public override string ToString() => Value;
}
