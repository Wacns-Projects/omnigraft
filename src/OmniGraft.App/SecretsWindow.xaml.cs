using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Keys and passwords that were left in conversations, always masked. Names can be hidden while it is open: it writes them anew.</summary>
internal partial class SecretsWindow : Window, IWritesNames
{
    private readonly SecretsModel model;

    public Action<Chat, StepPlace> OpenChat { get; init; } = (_, _) => { };

    public SecretsWindow(SecretsModel model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        GrowingWindow.Follow(this, Root, () => new(Math.Max(360, 240 * TextSize.Scale), Math.Max(300, 240 * TextSize.Scale)));
        Width = Math.Min(680 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(620 * TextSize.Scale, SystemParameters.WorkArea.Height);
        SizeChanged += (_, _) => Fit();
        model.PropertyChanged += (_, _) => Fit();
        model.Told += () => MainWindow.Announce(StatusText);
        Loaded += (_, _) => { Fit(); LookButton.Focus(); };
        Closed += (_, _) => model.Close();
    }

    public void WriteAgain() => model.WriteAgain();

    /// The colour goes to the next step. Where there is little room, the list is worth more than what was read already, and what to do about a find scrolls with it.
    private void Fit()
    {
        if (model.HasLooked) LookButton.ClearValue(StyleProperty);
        else LookButton.SetResourceReference(StyleProperty, "AccentButtonStyle");
        var isShort = ActualHeight / TextSize.Scale < 440 && model.HasRows;
        // The title of the window says the same.
        Heading.Visibility = About.Visibility = isShort ? Visibility.Collapsed : Visibility.Visible;
        LookRow.Margin = new(0, isShort ? 0 : 8, 0, 0);
        model.AdvisesInList = isShort;
    }

    internal Task LookAsync() => model.LookAsync();
    /// For pictures.
    internal async Task ShowExampleAsync(string view)
    {
        var looking = LookAsync();
        if (view == "secrets-looking") while (model.Percent < 60) await Task.Delay(50);
        else await looking;
        if (view != "secrets-harmless") return;
        model.MarkOrUnmark();
        model.ShowsHarmless = true;
    }
    private async void Look(object sender, RoutedEventArgs e) => await model.LookOrStopAsync();

    private void Open(object sender, RoutedEventArgs e)
    {
        if (model.Selected is not { } row) return;
        if (!row.Hit.IsLoose) { OpenChat(row.Hit.Chat, row.Hit.Place); return; }
        model.ShowFile(row);
        if (AnswerText.Text.Length > 0) MainWindow.Announce(AnswerText);
    }
    private void OpenRow(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        Open(sender, e);
        e.Handled = true;
    }

    private void ListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Open(sender, e);
    }

    private void Mark(object sender, RoutedEventArgs e)
    {
        model.MarkOrUnmark();
        // The last one takes the buttons with it, and the answer too.
        if (!model.HasRows) LookButton.Focus();
        MainWindow.Announce(model.HasRows ? AnswerText : StatusText);
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
