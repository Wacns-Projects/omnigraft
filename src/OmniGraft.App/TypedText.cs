using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace OmniGraft.App;

/// <summary>Finds what somebody typed in a window and hasn't saved. A box that nobody thought of counts too, as long as something is in it.</summary>
internal static class TypedText
{
    /// Whoever sets this on a box takes care of its text over an update.
    public static readonly DependencyProperty IsKeptProperty = DependencyProperty.RegisterAttached("IsKept", typeof(bool), typeof(TypedText));
    public static void Keep(TextBox box) => box.SetValue(IsKeptProperty, true);

    /// Also in what isn't on screen now, such as another page.
    public static bool IsIn(DependencyObject whole) => OnlyHere.Everything(whole).Any(part => part switch
    {
        PasswordBox box => box.Password.Length > 0,
        DatePicker { IsDropDownOpen: true } => true,
        // It says the day that is chosen, unless another is just being typed.
        DatePickerTextBox { TemplatedParent: DatePicker its } box => box.Text != (its.SelectedDate?.ToString("d", Wording.Dates) ?? ""),
        ComboBox box => box.IsDropDownOpen,
        TextBox { IsReadOnly: false, Text.Length: > 0 } box => !(box.TemplatedParent is ComboBox { IsEditable: false }) && IsUnsaved(box),
        // It was emptied, and that isn't saved yet.
        TextBox box => BindingOf(box) is { IsDirty: true },
        _ => false,
    });

    private static bool IsUnsaved(TextBox box) => BindingOf(box) switch
    {
        { IsDirty: true } => true,
        // Handed over once the keyboard left it, which is where it is saved.
        { ParentBinding.UpdateSourceTrigger: UpdateSourceTrigger.LostFocus or UpdateSourceTrigger.Default } => false,
        _ => !(bool)box.GetValue(IsKeptProperty),
    };

    private static BindingExpression? BindingOf(TextBox box) => box.GetBindingExpression(TextBox.TextProperty);
}
