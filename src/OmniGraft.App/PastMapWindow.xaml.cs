using System.Windows;

namespace OmniGraft.App;

/// <summary>What each project was about, beside the conversations it leads to.</summary>
internal partial class PastMapWindow : Window
{
    private readonly PastMapModel model;

    public Action<string> Search { get; init; } = _ => { };

    public PastMapWindow(PastMapModel model)
    {
        DataContext = this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        GrowingWindow.Follow(this, Root, () => new(Math.Max(360, 240 * TextSize.Scale), Math.Max(300, 240 * TextSize.Scale)));
        Width = Math.Min(680 * TextSize.Scale, SystemParameters.WorkArea.Width);
        Height = Math.Min(680 * TextSize.Scale, SystemParameters.WorkArea.Height);
        Loaded += async (_, _) => await model.ReadAsync();
        Closed += (_, _) => model.Close();
    }

    private void SearchTopic(object sender, RoutedEventArgs e) => Search(((PastTopicRow)((FrameworkElement)sender).DataContext).Word);
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
