namespace OmniGraft.App;

/// <summary>How the app looks to the person's eyes: its clock, colours and size. Each choice shows at once.</summary>
internal sealed partial class MainModel
{
    public Accent Accent { get => Settings.Accent; set { Choose(() => Settings.Accent = value); ThemeChanged?.Invoke(); } }
    public bool ClearColours { get => Settings.ClearColours; set { Choose(() => Settings.ClearColours = value); ThemeChanged?.Invoke(); } }

    public int Zoom { get => Settings.Zoom; set => Choose(() => (Settings.Zoom, TextSize.Zoom) = (value, value / 100.0)); }
    public string ZoomNote => $"{ZoomKeys.Note(Keys)} It makes everything larger or smaller, on top of the text size of Windows.";
    /// Those that make a difference beside the text size of Windows, and the one there is.
    public IReadOnlyList<Choice<int>> ZoomChoices => [.. Settings.ZoomChoices.Where(z => TextSize.Fits(z) || z == Settings.Zoom).Select(z => new Choice<int>(z, $"{z}%"))];

    /// One step larger or smaller, or back to 100% for 0. Says what came of it.
    public string ZoomBy(int step)
    {
        var (all, before) = (ZoomChoices.Select(z => z.Key).ToList(), Zoom);
        var now = step == 0 ? 100 : all[Math.Clamp(all.IndexOf(before) + step, 0, all.Count - 1)];
        if (now != before) Zoom = now;
        return now != before ? $"Zoom {now}%" : step == 0 ? "The zoom is 100% already" : $"Zoom {now}%, which is the {(step > 0 ? "largest" : "smallest")}";
    }

    public ClockFormat Clock
    {
        get => Settings.Clock;
        set
        {
            if (value == Settings.Clock) return;
            // Nothing new is said with it, so nothing is read out again.
            Messages.Rewrite(() =>
            {
                Settings.Clock = ClockTime.Choice = value;
                // The strip can hold what notifications told, with their times.
                if (words is not null) Message = words();
                Changed("");
                foreach (var row in AllRows) row.TimesChanged();
                Several.NamesChanged();
                ShowUsage();
                Awake.TimesChanged();
                Storage.NamesChanged();
                backup?.Again();
                Health.TimesChanged();
                Faults.Show();
                ClockChanged?.Invoke();
            });
            SaveSettings();
        }
    }
    /// Another clock was chosen. What isn't bound to the model has to be written anew.
    public event Action? ClockChanged;

    /// The line beside Refresh, for the choice of the clock, as limits can also say how long it takes. A time after noon, as only that differs.
    public string ClockExample => $"Times then look like “{UpdatedAt(new DateTimeOffset(now().Date.AddHours(14.5), now().Offset))}”.";
    private static string UpdatedAt(DateTimeOffset at) => $"Updated {ClockTime.Text(at)}";

    /// Made up, with the person's own choices about limits: enough, less, and used up almost. Without a choice of amber, two are enough.
    public IReadOnlyList<LimitRow> ExampleLimits
    {
        get
        {
            var today = new DateTimeOffset(now().Date.AddHours(9), now().Offset);
            var (red, amber) = ((double)RedBelow, (double)AmberBelow);
            return [.. new[] { 72, (red + (amber > red ? amber : 40)) / 2, red * 0.6 }.Select((left, i) => LimitRow.From(new($"Example {"ABC"[i]}", left, today.AddHours(5.5)), Settings, today))
                // Beside a bar there is no room for it.
                .Select(r => Rings ? r : r with { Resets = "" })];
        }
    }
}
