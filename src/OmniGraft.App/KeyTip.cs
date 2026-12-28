using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Shows the key that an action has now: under the mouse and to a screen reader, or in the text itself.
/// A button has local:KeyTip.For="Refresh" local:KeyTip.Text="Refresh usage". The key comes after it in brackets, or where {key} stands. Without a key, the brackets are gone too.</summary>
internal static class KeyTip
{
    /// Set on a window, and known to all in it.
    public static readonly DependencyProperty KeysProperty = DependencyProperty.RegisterAttached("Keys", typeof(AppKeys), typeof(KeyTip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static AppKeys? GetKeys(DependencyObject on) => (AppKeys?)on.GetValue(KeysProperty);
    public static void SetKeys(DependencyObject on, AppKeys? keys) => on.SetValue(KeysProperty, keys);
    /// For the windows that nobody told, such as a question of an agent. Set once by the app itself.
    public static AppKeys? Everywhere { get; set; }
    /// Those of its window, or of the one that a dialog was opened from.
    public static AppKeys Of(DependencyObject on)
    {
        for (var at = on; at is not null; at = Window.GetWindow(at)?.Owner) if (GetKeys(at) is { } keys) return keys;
        return Everywhere ?? AppKeys.Originals;
    }

    public static readonly DependencyProperty ForProperty = DependencyProperty.RegisterAttached("For", typeof(KeyAction?), typeof(KeyTip), new(null, Show));
    public static KeyAction? GetFor(DependencyObject on) => (KeyAction?)on.GetValue(ForProperty);
    public static void SetFor(DependencyObject on, KeyAction? action) => on.SetValue(ForProperty, action);

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(KeyTip), new("", Show));
    public static string GetText(DependencyObject on) => (string)on.GetValue(TextProperty);
    public static void SetText(DependencyObject on, string text) => on.SetValue(TextProperty, text);

    /// Keys that do the same and can't be changed, such as Alt+R.
    public static readonly DependencyProperty AlsoProperty = DependencyProperty.RegisterAttached("Also", typeof(string), typeof(KeyTip), new("", Show));
    public static string GetAlso(DependencyObject on) => (string)on.GetValue(AlsoProperty);
    public static void SetAlso(DependencyObject on, string keys) => on.SetValue(AlsoProperty, keys);

    private static void Show(DependencyObject on, DependencyPropertyChangedEventArgs e)
    {
        if (on is not FrameworkElement part || GetFor(on) is not { } action) return;
        var (text, also) = (GetText(on), KeyCombination.InWords(GetAlso(on)));
        if (part is TextBlock) { part.SetBinding(TextBlock.TextProperty, Now(k => In(text, k.Text(action), also))); return; }
        part.SetBinding(FrameworkElement.ToolTipProperty, Now(k => In(text, k.Text(action), also) is { Length: > 0 } tip ? tip : null));
        part.SetBinding(AutomationProperties.AcceleratorKeyProperty, Now(k => k.Text(action)));
    }

    internal static string In(string text, string key, string also)
    {
        // The plus of “Ctrl++” would go to the other end from right to left.
        var keys = key.Length > 0 && also.Length > 0 ? Phrase.Of($"{key} or {also}") : Phrase.Apart(key + also);
        if (text.Length == 0) return keys;
        return (text.Contains("{key}") ? text : text + "{key}").Replace("{key}", keys.Length > 0 ? $" ({keys})" : "");
    }

    /// Bindings, as they don't keep a page or a line of a list that is gone.
    private static MultiBinding Now(Func<AppKeys, string?> text)
    {
        var self = new RelativeSource(RelativeSourceMode.Self);
        return new()
        {
            Mode = BindingMode.OneWay, Converter = new Words(text),
            Bindings = { new Binding { Path = new("(0)", KeysProperty), RelativeSource = self }, new Binding { Path = new("(0).Version", KeysProperty), RelativeSource = self, FallbackValue = 0 } },
        };
    }

    private sealed class Words(Func<AppKeys, string?> text) : IMultiValueConverter
    {
        public object? Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) => text(values[0] as AppKeys ?? AppKeys.Originals);
        public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
