using System.Collections;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One category of the settings, with its cards.</summary>
internal sealed class SettingCategory : StackPanel
{
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "";
    /// A list shows this, and a screen reader reads it.
    public override string ToString() => Title;
}

/// <summary>A few lines that belong together, under a heading.</summary>
internal sealed class SettingCard : ItemsControl
{
    public static readonly DependencyProperty HeadingProperty = DependencyProperty.Register(nameof(Heading), typeof(string), typeof(SettingCard), new("")),
        NoteProperty = DependencyProperty.Register(nameof(Note), typeof(string), typeof(SettingCard), new(""));

    public string Heading { get => (string)GetValue(HeadingProperty); set => SetValue(HeadingProperty, value); }
    /// What holds for all of its lines, below them.
    public string Note { get => (string)GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
}

/// <summary>One setting: its name and a short explanation, its control as the content, and what needs the whole width below them.
/// A new one is this, inside a SettingCard of its category in SettingsPage.xaml:
/// &lt;local:SettingLine Text="_Name" Note="Short explanation" IsEnabled="{Binding …}">&lt;CheckBox Style="{StaticResource Switch}" IsChecked="{Binding …}" />&lt;/local:SettingLine>
/// The search of Settings finds it by itself. Words="…" adds what people may call it.
/// The name and the explanation are also told to a screen reader, unless the control has its own.</summary>
internal sealed class SettingLine : ContentControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(SettingLine), new("")),
        NoteProperty = DependencyProperty.Register(nameof(Note), typeof(string), typeof(SettingLine), new("")),
        NoteIsMessageProperty = DependencyProperty.Register(nameof(NoteIsMessage), typeof(bool), typeof(SettingLine)),
        BelowProperty = DependencyProperty.Register(nameof(Below), typeof(object), typeof(SettingLine), new(null, (d, e) => ((SettingLine)d).BelowChanged(e.OldValue, e.NewValue))),
        IsFoundProperty = DependencyProperty.Register(nameof(IsFound), typeof(bool), typeof(SettingLine)),
        InfoProperty = DependencyProperty.Register(nameof(Info), typeof(string), typeof(SettingLine), new("")),
        RoomProperty = DependencyProperty.Register(nameof(Room), typeof(double), typeof(SettingLine), new(double.PositiveInfinity)),
        ControlProperty = DependencyProperty.Register(nameof(Control), typeof(FrameworkElement), typeof(SettingLine), new(null, (d, _) => ((SettingLine)d).Join()));

    private FrameworkElement? words;
    private bool pressed;

    /// With the letter that Alt goes with.
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Note { get => (string)GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
    /// What somebody new to the subject has to know, behind a small button beside the name. Only where the name and the note can't say it, and never a warning.
    public string Info { get => (string)GetValue(InfoProperty); set => SetValue(InfoProperty, value); }
    /// The explanation says how something went, so it can be copied like any message.
    public bool NoteIsMessage { get => (bool)GetValue(NoteIsMessageProperty); set => SetValue(NoteIsMessageProperty, value); }
    /// Other words that people would type to find it. The search knows its name, explanation and choices by itself.
    public string Words { get; set; } = "";
    /// Has a frame, as the search has just led here.
    public bool IsFound { get => (bool)GetValue(IsFoundProperty); set => SetValue(IsFoundProperty, value); }
    public object? Below { get => GetValue(BelowProperty); set => SetValue(BelowProperty, value); }
    /// How wide its control may be. What has a width of its own is no wider than this, or large text in a narrow window would cut it off.
    public double Room { get => (double)GetValue(RoomProperty); set => SetValue(RoomProperty, value); }
    /// The control that the name belongs to. Only needed when the content is more than that control.
    public FrameworkElement? Control { get => (FrameworkElement?)GetValue(ControlProperty); set => SetValue(ControlProperty, value); }

    /// Its name in English, by which the code finds it whatever the language is. Null while that is the one on screen.
    internal string? English { get; set; }

    internal FrameworkElement? Named => Control ?? Content as System.Windows.Controls.Control;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        words = GetTemplateChild("Words") as FrameworkElement;
        if (Info.Length > 0 && GetTemplateChild("InfoButton") is ToggleButton info)
        {
            AutomationProperties.SetName(info, Phrase.Of($"What does “{Text.Replace("_", "")}” mean?"));
            info.Checked += (_, _) => MainWindow.Tell(info, Info);
        }
        Join();
    }

    private void Join()
    {
        if (GetTemplateChild("NameLabel") is not Label label || Named is not { } control) return;
        label.Target = control;
        if (Unset(control, AutomationProperties.NameProperty)) AutomationProperties.SetName(control, Text.Replace("_", ""));
        if (Unset(control, AutomationProperties.HelpTextProperty)) control.SetBinding(AutomationProperties.HelpTextProperty, new Binding(nameof(Note)) { Source = this });
    }

    // Not by its local value: in a template of data, what is written there isn't one.
    private static bool Unset(FrameworkElement control, DependencyProperty property) => DependencyPropertyHelper.GetValueSource(control, property).BaseValueSource == BaseValueSource.Default;

    /// Opens the explanation behind the small button.
    internal void ShowInfo() { if (GetTemplateChild("InfoButton") is ToggleButton info) info.IsChecked = true; }

    // The name of a switch belongs to what can be clicked, as with any checkbox.
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { base.OnMouseLeftButtonDown(e); pressed = words?.IsMouseOver == true; }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (pressed && words?.IsMouseOver == true) Toggle();
        pressed = false;
    }

    internal void Toggle()
    {
        if (Named is not ToggleButton { IsEnabled: true } box || box is not (CheckBox or Unfold)) return;
        box.Focus();
        box.SetCurrentValue(ToggleButton.IsCheckedProperty, box.IsChecked != true);
        box.RaiseEvent(new(ButtonBase.ClickEvent, box));
    }

    // Part of the page like the content is, so that bindings in it find their names and their model.
    private void BelowChanged(object? old, object? now) { RemoveLogicalChild(old); AddLogicalChild(now); }
    protected override IEnumerator LogicalChildren
    {
        get
        {
            var inside = base.LogicalChildren;
            while (inside.MoveNext()) yield return inside.Current;
            if (Below is { } below) yield return below;
        }
    }
}

/// <summary>The control of a line whose rest is hidden at first. The name of the line belongs to it.</summary>
internal sealed class Unfold : ToggleButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(Unfold its) : ToggleButtonAutomationPeer(its), IExpandCollapseProvider
    {
        // It is open or closed, and neither on nor off.
        public override object? GetPattern(PatternInterface pattern) => pattern switch { PatternInterface.ExpandCollapse => this, PatternInterface.Toggle => null, _ => base.GetPattern(pattern) };
        public ExpandCollapseState ExpandCollapseState => its.IsChecked == true ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
        public void Expand() { if (its.IsChecked != true) its.OnClick(); }
        public void Collapse() { if (its.IsChecked == true) its.OnClick(); }
    }
}

/// <summary>A warning where something risky is done or explained: the sign and the words beside it.</summary>
internal sealed class CautionText : DockPanel
{
    private readonly TextBlock words = new() { TextWrapping = TextWrapping.Wrap };

    public CautionText()
    {
        var sign = new TextBlock { Text = "\uE7BA", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, Margin = new(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        sign.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        AppFont.SetBeside(sign, 14);
        AutomationProperties.SetName(sign, Phrase.Of("Caution"));
        Children.Add(sign);
        Children.Add(words);
    }

    public string Text { get => words.Text; set => words.Text = value; }
}

/// <summary>Puts the second part at the right of the first one, or below it where that leaves too little room for the words.</summary>
internal sealed class BesideOrBelow : Panel
{
    private const double Gap = 16, Words = 180;
    private bool isBelow;

    protected override Size MeasureOverride(Size room)
    {
        var (words, control) = (InternalChildren[0], InternalChildren[1]);
        var endless = new Size(double.PositiveInfinity, double.PositiveInfinity);
        if (TemplatedParent is SettingLine line) line.Room = room.Width;
        words.Measure(endless);
        control.Measure(endless);
        // Boxes to choose from stand in one column, also beside a short name. Something small may stay beside one.
        var needs = control.DesiredSize.Width > Words ? Words : Math.Min(words.DesiredSize.Width, Words);
        isBelow = control.DesiredSize.Width > 0 && room.Width - control.DesiredSize.Width - Gap < needs;
        if (isBelow) control.Measure(new(room.Width, double.PositiveInfinity));
        var beside = control.DesiredSize.Width > 0 && !isBelow ? control.DesiredSize.Width + Gap : 0;
        words.Measure(new(Math.Max(0, room.Width - beside), double.PositiveInfinity));
        var (first, second) = (words.DesiredSize, control.DesiredSize);
        var width = double.IsInfinity(room.Width) ? first.Width + beside : room.Width;
        return new(width, isBelow ? first.Height + Gap / 2 + second.Height : Math.Max(first.Height, second.Height));
    }

    protected override Size ArrangeOverride(Size room)
    {
        var (words, control) = (InternalChildren[0], InternalChildren[1]);
        var (first, second) = (words.DesiredSize, control.DesiredSize);
        if (isBelow)
        {
            words.Arrange(new(0, 0, room.Width, first.Height));
            control.Arrange(new(0, first.Height + Gap / 2, Math.Min(second.Width, room.Width), second.Height));
            return room;
        }
        var beside = second.Width > 0 ? second.Width + Gap : 0;
        words.Arrange(new(0, (room.Height - first.Height) / 2, Math.Max(0, room.Width - beside), first.Height));
        control.Arrange(new(Math.Max(0, room.Width - second.Width), (room.Height - second.Height) / 2, second.Width, second.Height));
        return room;
    }
}
