using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Every key of OmniGraft, to look up and to change. Each change counts at once.</summary>
internal partial class KeysDialog : Window
{
    private readonly MainModel model;
    private readonly List<ChangingKey> changing = [];
    /// By their Id. A line can name a key that is changed in another one.
    private readonly Dictionary<string, (SettingLine Line, TextBlock Keys)> others = [];

    public KeysDialog(MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 560, mostHeight: 760);
        foreach (var (name, lines) in KeyList.Of(model))
        {
            var card = new SettingCard { Heading = name };
            foreach (var line in lines)
            {
                if (line.Action is { } action)
                {
                    var its = new ChangingKey(model.Keys, action, Changing) { IsPressed = () => IsPressed };
                    changing.Add(its);
                    card.Items.Add(its.Line);
                }
                else
                {
                    var keys = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
                    var its = new SettingLine { Content = keys };
                    others.Add(line.Id, (its, keys));
                    card.Items.Add(its);
                }
            }
            Groups.Children.Add(card);
        }
        ShowAll();
        model.Keys.PropertyChanged += KeysChanged;
        Loaded += (_, _) => AppPage.GiveKeyboard(changing[0].Button);
        // Another program is in front, and a key that is pressed there isn't meant for this.
        Deactivated += (_, _) => Leave();
        Closed += (_, _) => { Leave(); model.Keys.PropertyChanged -= KeysChanged; };
        // Closed only now, or the button that was pressed would move away from under the mouse. It opens its own line first.
        PreviewMouseLeftButtonDown += (_, _) => IsPressed = true;
        PreviewMouseLeftButtonUp += (_, _) => { IsPressed = false; Dispatcher.BeginInvoke(() => { foreach (var its in changing.Where(c => !c.IsWaiting)) its.Leave(keepsKeyboard: false); }); };
        PreviewKeyDown += (_, e) =>
        {
            // Let go outside, which isn't told.
            IsPressed = false;
            // Held since it did something here, it would go on and close the window.
            if (e.IsRepeat && e.Key is (Key.Escape or Key.Enter)) { e.Handled = true; return; }
            if (e.Key != Key.Escape || changing.Find(c => c.IsOpen) is not { } open) return;
            e.Handled = true;
            open.Stay();
        };
    }

    private void KeysChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowAll();

    /// One change can give or take a key elsewhere in the list.
    private void ShowAll()
    {
        AllText.Visibility = Visibility.Collapsed;
        foreach (var its in changing) its.Show();
        foreach (var line in KeyList.Of(model).SelectMany(g => g.Lines)) if (others.TryGetValue(line.Id, out var its)) (its.Line.Text, its.Keys.Text) = (line.Does, line.Keys);
        AllButton.IsEnabled = model.Keys.AnyChanged;
    }

    /// The mouse is.
    private bool IsPressed { get; set; }

    private void Leave() { foreach (var its in changing) its.Leave(keepsKeyboard: false); }

    /// Only one at a time.
    private void Changing(ChangingKey now) { foreach (var its in changing.Where(c => c != now)) its.Leave(keepsKeyboard: false); }

    internal ChangingKey Of(KeyAction action) => changing.Single(c => c.Action == action);

    private void GoBackForAll(object sender, RoutedEventArgs e)
    {
        if (!QuestionBox.Asks(this, Phrase.Of("Go back to the original keys?") + "\n\n" + Phrase.Of("The keys that you chose in this list are forgotten. Those for every program stay."), Phrase.Of("Keyboard shortcuts"), MessageBoxImage.Question)) return;
        GoBackForAll();
    }

    internal void GoBackForAll()
    {
        // The button goes off with it, and would take the keyboard along.
        AppPage.GiveKeyboard(CloseButton);
        model.Keys.GoBackForAll();
        // The lines say why.
        var without = model.Keys.There.Where(a => model.Keys.WhyNone(a).Length > 0).Select(AppKeys.Does).ToList();
        AllText.Text = without.Count == 0 ? Phrase.Of("All keys are the original ones again.") : Phrase.Of($"The original keys are back. Not free, so without a key: {string.Join("; ", without)}.");
        AllText.Visibility = Visibility.Visible;
        MainWindow.Tell(CloseButton, AllText.Text);
    }
}

/// <summary>One line with a key that can be changed: a button with the key, and below it what is said while another one is being pressed.</summary>
internal sealed class ChangingKey
{
    private readonly AppKeys keys;
    private readonly Action<ChangingKey> opened;
    private readonly TextBlock said = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 8) };
    private readonly StackPanel below = new() { Visibility = Visibility.Collapsed };

    public ChangingKey(AppKeys keys, KeyAction action, Action<ChangingKey> opened)
    {
        (this.keys, Action, this.opened) = (keys, action, opened);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(said, System.Windows.Automation.AutomationLiveSetting.Polite);
        var does = AppKeys.Does(action);
        None = Made(Phrase.Of("No key"), Phrase.Of($"No key for: {does}"), () => { keys.TakeAway(action); return null; });
        Back = Made(Phrase.Of("Original", "a key"), Phrase.Of($"Original key for: {does}"), () => keys.GoBack(action));
        Cancel = Made(Phrase.Of("Cancel"), Phrase.Of("Cancel choosing a key"), () => null);
        var buttons = new WrapPanel { Children = { None, Back, Cancel } };
        below.Children.Add(said);
        below.Children.Add(buttons);
        Line = new() { Text = does, Content = Button, Below = below };
        Button.Click += (_, _) => { if (IsWaiting) Stay(); else Open(); };
        // Also from the buttons below, as the line still asks for a key then. Space presses those.
        Line.PreviewKeyDown += (_, e) => { if (IsWaiting && (Button.IsKeyboardFocusWithin || KeyList.Of(e) != Key.Space)) e.Handled = Press(KeyList.Of(e), Keyboard.Modifiers, e.IsRepeat); };
        // The keyboard went to another line, so this one waits for no key any more.
        Line.IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is not false) return;
            // The mouse is on a button further down, and closing this now would pull it away.
            if (IsPressed()) Stop(); else Leave(keepsKeyboard: false);
        };
    }

    public KeyAction Action { get; }
    public Func<bool> IsPressed { get; init; } = () => false;
    public SettingLine Line { get; }
    public Button Button { get; } = new() { MinWidth = 108 };
    public Button None { get; }
    public Button Back { get; }
    public Button Cancel { get; }
    public bool IsOpen => below.Visibility == Visibility.Visible;
    /// Open, and the next key counts.
    public bool IsWaiting { get; private set; }
    public string Said => said.Text;

    private Button Made(string text, string spoken, Func<string?> does)
    {
        var button = new Button { Content = text, Margin = new(0, 0, 8, 4) };
        System.Windows.Automation.AutomationProperties.SetName(button, spoken);
        button.Click += (_, _) => { if (does() is { } problem) Refuse(problem); else Done(); };
        return button;
    }

    /// Null when it has none.
    private string? Now => keys.Text(Action) is { Length: > 0 } key ? key : null;
    private string Stays => Now is null ? Phrase.Of("There is still no key here.") : Phrase.Of($"{Now} stays.");

    public void Show()
    {
        var (original, isHidden) = (keys.Original(Action)?.ToString(), keys.IsHiddenPage(Action));
        Button.Content = IsWaiting ? Phrase.Of("Press a key…") : Now ?? Phrase.Of("None", "a key");
        System.Windows.Automation.AutomationProperties.SetName(Button, string.Join(Phrase.Comma, [AppKeys.Does(Action), Now ?? Phrase.Of("no key"), .. IsWaiting ? [Phrase.Of("press a key")] : Array.Empty<string>()]));
        Line.NoteIsMessage = keys.WhyNone(Action).Length > 0;
        Line.Note = keys.WhyNone(Action) is { Length: > 0 } why ? why : isHidden ? Phrase.Of("Hidden from the menu, so it has no number.") + " " + Phrase.Of(Now is not null ? "Your key still opens it" : keys.IsChanged(Action) ? "You chose no key, so it gets none in the menu either" : "You can choose a key for it")
            : !keys.IsChanged(Action) ? "" : !AppKeys.IsPage(Action) ? Phrase.Of($"Originally {original}")
            : $"{Phrase.Of($"Originally {original}, its place in the menu.")} {Phrase.Of(Now is null ? "No key stays when you move it" : "Your key stays when you move it")}";
        Back.Content = original is null ? Phrase.Of("Original: its number in the menu") : Phrase.Of($"Original: {original}");
        Back.Visibility = keys.IsChanged(Action) ? Visibility.Visible : Visibility.Collapsed;
        None.Visibility = Now is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Open()
    {
        opened(this);
        below.Visibility = Visibility.Visible;
        IsWaiting = true;
        Button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        keys.Choosing = problem => Say($"{problem} {Stays}");
        Show();
        AppPage.GiveKeyboard(Button);
        Say($"{Phrase.Of("Press Ctrl with a letter or digit, or an F key.")} {(Now is null ? Phrase.Of("Esc leaves it without one.") : Phrase.Of($"Esc keeps {Now}."))}", isProblem: false);
        Line.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Line.BringIntoView());
    }

    /// Ended without a change, which can be seen but has to be said.
    public void Stay()
    {
        if (!IsOpen) return;
        Leave(keepsKeyboard: true);
        MainWindow.Tell(Button, Stays);
    }

    /// No key counts any more, but nothing moves yet.
    private void Stop()
    {
        if (!IsWaiting) return;
        IsWaiting = false;
        Button.ClearValue(FrameworkElement.StyleProperty);
        keys.Choosing = null;
        Show();
    }

    public void Leave(bool keepsKeyboard)
    {
        if (!IsOpen) return;
        // Before the part with the keyboard goes away.
        if (keepsKeyboard) AppPage.GiveKeyboard(Button);
        below.Visibility = Visibility.Collapsed;
        Stop();
    }

    /// False for a key that means something else here, so that the keyboard can go on or leave.
    internal bool Press(Key key, ModifierKeys held, bool repeats = false)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Tab or Key.Enter or Key.Escape
            || key == Key.F4 && held == ModifierKeys.Alt) return false;
        if (repeats) return true;
        var problem = held.HasFlag(ModifierKeys.Windows) ? Phrase.Of("Windows keeps the keys together with its own.") : keys.Choose(Action, AppKeys.Of(key, held));
        if (problem is null) Done(); else Refuse(problem);
        return true;
    }

    private void Refuse(string problem)
    {
        AppPage.GiveKeyboard(Button);
        Say($"{problem} {Stays} {Phrase.Of("Press another one.")}");
    }

    private void Done()
    {
        var was = IsOpen;
        Leave(keepsKeyboard: true);
        if (was) MainWindow.Tell(Button, Phrase.Of($"{AppKeys.Does(Action)}: {Now ?? Phrase.Of("no key")}"));
    }

    private void Say(string text, bool isProblem = true)
    {
        (said.Text, said.FontWeight) = (text, isProblem ? FontWeights.SemiBold : FontWeights.Normal);
        said.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (IsOpen) MainWindow.Announce(said); });
    }
}
