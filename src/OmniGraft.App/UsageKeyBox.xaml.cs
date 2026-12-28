using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Takes the combination that is pressed in it. Its data is an AnywhereKey, the one for usage unless its names say otherwise.</summary>
internal partial class UsageKeyBox : UserControl
{
    public UsageKeyBox()
    {
        InitializeComponent();
        Languages.Dress(this);
    }

    private string label = "", words = "";
    /// Set in the page itself, in English and after Dress, as the search of Settings reads them there.
    public string Label { get => Line.Text; set => Languages.Rename(Line, label = value, words); }
    public string Words { get => Line.Words; set { words = value; if (label.Length > 0) Languages.Rename(Line, label, words); else Line.Words = value; } }
    public string OffName { get => System.Windows.Automation.AutomationProperties.GetName(OffButton); set => System.Windows.Automation.AutomationProperties.SetName(OffButton, Languages.FromPage(value)); }

    private void Entered(object sender, KeyboardFocusChangedEventArgs e) => ((AnywhereKey)DataContext).Choosing = Announce;
    private void Left(object sender, KeyboardFocusChangedEventArgs e) => ((AnywhereKey)DataContext).Choosing = null;

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        var key = e.Key switch { Key.System => e.SystemKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, _ => e.Key };
        e.Handled = Take(key, Keyboard.Modifiers);
    }

    /// False for a key that means something else here, so that the keyboard can leave the box and the window.
    internal bool Take(Key key, ModifierKeys held)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Tab or Key.Enter or Key.Escape
            || key == Key.F4 && held == ModifierKeys.Alt) return false;
        ((AnywhereKey)DataContext).Choose(new(held.HasFlag(ModifierKeys.Control), held.HasFlag(ModifierKeys.Alt), held.HasFlag(ModifierKeys.Shift), KeyInterop.VirtualKeyFromKey(key)));
        Announce();
        return true;
    }

    private void TurnOff(object sender, RoutedEventArgs e)
    {
        // The button goes off with it, and would take the keyboard along.
        KeyBox.Focus();
        ((AnywhereKey)DataContext).TurnOff();
        Announce();
    }

    private void Announce() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MainWindow.Announce(StateText));
}
