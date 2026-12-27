namespace OmniGraft.App;

/// <summary>How the app looks to the person's eyes: its clock, numbers, colours, font and size. Each choice shows at once.</summary>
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
            if (value != Settings.Clock) WriteAnew(() => Settings.Clock = ClockTime.Choice = value);
        }
    }

    public NumberForm NumberForm
    {
        // One of a later version is none.
        get => Enum.IsDefined(Settings.NumberForm) ? Settings.NumberForm : NumberForm.Windows;
        set
        {
            if (value != NumberForm) WriteAnew(() => Settings.NumberForm = Numbers.Choice = value);
        }
    }
    /// "" for the original one, also when the chosen one is no longer on the PC.
    public string Font
    {
        get => Settings.Font is { Length: > 0 } font && AppFont.IsHere(font) ? font : "";
        // A list that is filled anew has nothing chosen for a moment.
        set { if (value is not null && value != Font) ChooseText(value, LineSpace); }
    }
    public LineSpace LineSpace
    {
        get => Enum.IsDefined(Settings.LineSpace) ? Settings.LineSpace : LineSpace.Normal;
        set { if (value != LineSpace) ChooseText(Settings.Font ?? "", value); }
    }
    /// It can come from a backup of another PC, or have been removed since.
    public string FontNote => Settings.Font is { Length: > 0 } font && Font.Length == 0 ? $"“{font}” isn’t on this PC, so the original is used until it is."
        : "A font with wider letters is made a little smaller, so that everything still fits.";
    public bool HasOwnText => Settings.Font is { Length: > 0 } || Settings.LineSpace != LineSpace.Normal;
    public void PutTextBack() => ChooseText("", LineSpace.Normal);

    private void ChooseText(string font, LineSpace space) => Choose(() =>
    {
        (Settings.Font, Settings.LineSpace) = (font, space);
        AppFont.Choose(Font, LineSpace);
    });

    /// Before the first window: what was chosen earlier, or what a restore or a reset has just put into the settings.
    public void TakeLook()
    {
        (ClockTime.Choice, Numbers.Choice) = (Clock, NumberForm);
        AppFont.Choose(Font, LineSpace);
    }

    /// By an example, as people know the marks they want and not which country has them.
    public static IReadOnlyList<Choice<NumberForm>> NumberForms { get; } =
        [.. Enum.GetValues<NumberForm>().Select(f => new Choice<NumberForm>(f, f == NumberForm.Windows ? "Same as Windows" : Numbers.Sample(f)))];
    /// Written by the same code as the real ones.
    public string NumberExample => $"A price then looks like “{Wording.Money(new(1234.56m, "USD"))}”, and tokens like “{Wording.Tokens(12_300_000)}”. Type numbers the same way. Exported files stay as they are.";

    /// Every text with a time or a number.
    private void WriteAnew(Action choose)
    {
        // Nothing new is said with it, so nothing is read out again.
        Messages.Rewrite(() =>
        {
            choose();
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
    /// Another clock or form of numbers was chosen. What isn't bound to the model has to be written anew.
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
