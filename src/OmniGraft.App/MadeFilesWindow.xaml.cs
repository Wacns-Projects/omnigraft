using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The files that one conversation wrote or changed.</summary>
internal partial class MadeFilesWindow : Window
{
    private readonly MadeFilesModel model;

    public MadeFilesWindow(MadeFilesModel model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        GrowingWindow.Follow(this, Root, () => new(Math.Max(360, 240 * TextSize.Scale), Math.Max(360, 300 * TextSize.Scale)));
        Width = Math.Min(660 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(620 * TextSize.Scale, SystemParameters.WorkArea.Height);
        // In a small window the files need the room more.
        Root.SizeChanged += (_, _) => Foot.MaxHeight = Math.Max(60, Root.ActualHeight * (Root.ActualHeight < 420 ? 0.25 : 0.42));
        // What there is to say below differs from file to file, and must not push the chosen one out of sight.
        List.SizeChanged += (_, _) => { if (model.Selected is { } row) List.ScrollIntoView(row); };
        Loaded += async (_, _) =>
        {
            FocusRow();
            await LookAsync();
        };
        Closed += (_, _) => model.Close();
    }

    public void TimesChanged() => model.TimesChanged();

    private async Task LookAsync()
    {
        if (await model.LookAsync() && IsLoaded) MainWindow.Announce(StatusText);
    }

    private void FocusRow()
    {
        List.UpdateLayout();
        if (model.Selected is not { } row) return;
        List.ScrollIntoView(row);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    private async Task ActAsync(bool opens)
    {
        // The buttons are off for a moment, which leaves the keyboard nowhere.
        var pressed = new[] { OpenButton, ShowButton }.FirstOrDefault(b => b.IsKeyboardFocused);
        await model.ActAsync(opens, text => QuestionBox.Asks(this, text, Phrase.Of("A file on another computer")), () => HiddenNames.MayShowReal(this));
        if (!IsLoaded) return;
        if (pressed is not null && (Keyboard.FocusedElement is null or Window || Keyboard.FocusedElement == pressed)) GiveBack(pressed);
        MainWindow.Announce(model.Said.Length > 0 ? SaidText : WhyText);
    }

    /// To the button, or the next one that is on. Explorer can be in front by now, and must stay there.
    private void GiveBack(Button pressed)
    {
        UpdateLayout();
        if (new[] { pressed, ShowButton }.FirstOrDefault(b => b.IsEnabled) is not { } button) FocusRow();
        else if (IsActive) button.Focus();
        else FocusManager.SetFocusedElement(this, button);
    }

    private async void Open(object sender, RoutedEventArgs e) => await ActAsync(opens: true);
    private async void ShowInFolder(object sender, RoutedEventArgs e) => await ActAsync(opens: false);
    private async void LookAgain(object sender, RoutedEventArgs e)
    {
        if (await model.LookAgainAsync() && IsLoaded) MainWindow.Announce(StatusText);
    }

    /// The first of the two that is possible.
    private async Task ActAsync() { if (model.CanOpen || model.CanShow) await ActAsync(model.CanOpen); }

    private async void ActOnRow(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        e.Handled = true;
        await ActAsync();
    }

    private async void ListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await ActAsync();
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
