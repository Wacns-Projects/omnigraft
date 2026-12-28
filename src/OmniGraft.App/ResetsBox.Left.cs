namespace OmniGraft.App;

/// What was chosen over an update that is installed while the window is left behind others.
internal partial class ResetsBox
{
    /// 7 days, as a time line.
    private const int UsualPeriod = 1, UsualForm = 0;

    /// Null while the file is being written. What came of that stands beside the button, as any other message.
    internal LeftResets? Noted() => !SaveButton.IsEnabled ? null
        : new() { Period = PeriodChoice.SelectedIndex, IsList = FormChoice.SelectedIndex == 1, Chosen = (Lines.SelectedItem as ResetRow)?.Key ?? "" };

    /// What the person chose since stays.
    internal void PutBack(LeftResets its)
    {
        if (PeriodChoice.SelectedIndex == UsualPeriod && its.Period >= 0 && its.Period < PeriodChoice.Items.Count) PeriodChoice.SelectedIndex = its.Period;
        if (FormChoice.SelectedIndex == UsualForm && its.IsList) FormChoice.SelectedIndex = 1;
        if (its.Chosen.Length > 0) Lines.SelectedItem ??= lines.FirstOrDefault(r => r.Key == its.Chosen);
    }
}
