using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The helper agents of one conversation, each to be read in a window of its own.</summary>
internal partial class HelpersWindow : Window
{
    private readonly HelpersModel model;

    public Action<Chat, string, StepPlace?> OpenChat { get; init; } = (_, _, _) => { };

    public HelpersWindow(HelpersModel model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        MinWidth = Math.Min(Math.Max(360, 240 * TextSize.Scale), SystemParameters.WorkArea.Width);
        Width = Math.Min(620 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MinHeight = Math.Min(Math.Max(300, 240 * TextSize.Scale), SystemParameters.WorkArea.Height);
        Height = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Loaded += async (_, _) =>
        {
            FocusRow();
            await CountAsync();
        };
        Closed += (_, _) => model.Close();
    }

    private async Task CountAsync()
    {
        if (await model.CountAsync() && IsLoaded) MainWindow.Announce(StatusText);
    }

    private void FocusRow()
    {
        List.UpdateLayout();
        if (model.Selected is not { } row) return;
        List.ScrollIntoView(row);
        List.UpdateLayout();
        (List.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }

    private void Open(object sender, RoutedEventArgs e) { if (model.Selected is { } row) OpenChat(row.Chat, "", null); }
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

    private async void ShowAll(object sender, RoutedEventArgs e)
    {
        model.ShowAll();
        FocusRow();
        await CountAsync();
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
