using System.Windows.Controls;

namespace OmniGraft.App;

/// <summary>How large everything is, and how times and numbers are written.</summary>
internal partial class SizeAndTimeBox : UserControl
{
    public SizeAndTimeBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        // The line moves away from under the mouse as everything grows.
        ZoomChoice.SelectionChanged += (_, _) => { if (ZoomChoice.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => ZoomChoice.BringIntoView()); };
        // Later, as it can come from this very box.
        void Again() => Dispatcher.BeginInvoke(ShowZooms);
        ModelFollower.Follow(this, _ => TextSize.Changed += Again, _ => TextSize.Changed -= Again, ShowZooms);
    }

    /// Those that make a difference depend on the text size of Windows.
    private void ShowZooms()
    {
        if (DataContext is not MainModel model || ZoomChoice.ItemsSource is IReadOnlyList<Choice<int>> old && old.SequenceEqual(model.ZoomChoices)) return;
        ZoomChoice.ItemsSource = model.ZoomChoices;
        ZoomChoice.GetBindingExpression(System.Windows.Controls.Primitives.Selector.SelectedValueProperty)?.UpdateTarget();
    }
}
