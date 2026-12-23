using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The sessions that are open now, with what each is doing.</summary>
internal partial class AgentsWindow : Window
{
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(2);
    private readonly AgentsModel model;
    private readonly DispatcherTimer timer = new() { Interval = LooksEvery };

    public Action<Chat, string, StepPlace?> OpenChat { get; init; } = (_, _, _) => { };

    public AgentsWindow(AgentsModel model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        model.Confirm = text => MessageBox.Show(this, text, "Stop session", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        MinWidth = Math.Min(Math.Max(360, 240 * TextSize.Scale), SystemParameters.WorkArea.Width);
        Width = Math.Min(620 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MinHeight = Math.Min(Math.Max(300, 280 * TextSize.Scale), SystemParameters.WorkArea.Height);
        Height = Math.Min(600 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Root.SizeChanged += (_, _) => Bar.MaxHeight = Root.ActualHeight / 2;
        timer.Tick += async (_, _) => { if (WindowState != WindowState.Minimized) await model.LookAsync(); };
        model.Told += () => { if (IsActive) MainWindow.Announce(StatusText); };
        // A row that moves gets a new container, and the keyboard goes to the list instead.
        var focused = false;
        model.Changing += () => focused = List.IsKeyboardFocusWithin;
        model.HasChanged += () => { if (focused && (Keyboard.FocusedElement as ListBoxItem)?.Content != model.Selected) FocusRow(); };
        Loaded += async (_, _) =>
        {
            await model.LookAsync();
            if (!IsLoaded) return;
            timer.Start();
            FocusRow();
        };
        Closed += (_, _) => { timer.Stop(); model.Close(); };
    }

    private void FocusRow()
    {
        List.UpdateLayout();
        if (model.Selected is not { } row) return;
        List.ScrollIntoView(row);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    private async void Go(object sender, RoutedEventArgs e)
    {
        await model.GoAsync();
        if (model.Problem.Length > 0 && IsLoaded) MainWindow.Announce(ProblemText);
    }

    private async void Stop(object sender, RoutedEventArgs e)
    {
        await model.StopAsync();
        if (model.Problem.Length > 0 && IsLoaded) MainWindow.Announce(ProblemText);
    }

    private async void Open(object sender, RoutedEventArgs e) { if (await model.ChatAsync() is { } chat && IsLoaded) OpenChat(chat, "", null); }

    private void OpenRow(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        Go(sender, e);
        e.Handled = true;
    }

    private void ListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Control) Open(sender, e);
        else Go(sender, e);
    }

    private void CloseWindow(object sender, ExecutedRoutedEventArgs e) => Close();
}
