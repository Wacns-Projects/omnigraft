using System.Text.Json;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The person's choices, in settings.json beside accounts.json.</summary>
internal sealed class Settings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static readonly int[] AlertChoices = [0, 5, 10, 20];

    /// Alert when less than this percentage is left. 0 is off.
    public int AlertBelow { get; set; } = 10;
    public bool CheckForUpdates { get; set; } = true;
    public bool ToldAboutTray { get; set; }
    /// Alerts already shown: account and limit, with the reset time of that window.
    public Dictionary<string, DateTimeOffset?> Alerted { get; set; } = [];

    public static Settings Load(string root)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathIn(root)), Json) ?? new();
            if (!AlertChoices.Contains(settings.AlertBelow)) settings.AlertBelow = 10;
            settings.Alerted ??= [];
            return settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string root) => Files.WriteAtomic(PathIn(root), JsonSerializer.Serialize(this, Json));

    private static string PathIn(string root) => Path.Combine(root, "settings.json");
}
