namespace OmniGraft.App;

internal sealed partial class MainModel
{
    /// The days the person works on, among which what is left of a weekly or monthly limit is shared.
    public bool WorksOn(DayOfWeek day) => !Settings.DaysOff.Contains(day);

    public void SetWorksOn(DayOfWeek day, bool works)
    {
        // One day stays, or there would be nothing to share among.
        if (works == WorksOn(day) || !works && Settings.DaysOff.Count >= 6) return;
        Choose(() => Settings.DaysOff = works ? [.. Settings.DaysOff.Where(d => d != day)] : [.. Settings.DaysOff.Append(day).Order()]);
    }
}
