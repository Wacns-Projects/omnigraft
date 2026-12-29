using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What a browser of its own means for an account, before the first time it opens and when it didn't.</summary>
internal partial class BrowserDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    private readonly string? page;

    public BrowserDialog(Window? owner, MainModel model, AccountRow row, string? problem = null, string? page = null)
    {
        (this.model, this.row, this.page) = (model, row, page);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        var site = OwnBrowser.Site(row.Account.Provider).Name;
        Title = Phrase.Of($"Open {site} as {row.Name}");
        Heading.Text = Phrase.Of($"Open {site} in a browser only for “{row.Name}”?");
        How.Text = Phrase.Of($"Your Edge or Chrome opens with a data folder of its own for this account, apart from your usual browser. Sign in there once yourself. The {Providers.Label(row.Account.Provider)} app keeps its own sign-in.");
        Caution.Text = Phrase.Of("The folder then holds a live web sign-in. Whoever can use your Windows account can open the page as this account.");
        // The focus starts on the button, and a screen reader reads only that.
        AutomationProperties.SetHelpText(Accept, $"{How.Text} {Caution.Text}");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(440 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        // What goes wrong would be said to nobody.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && !Accept.IsEnabled;
        Loaded += (_, _) => { Accept.Focus(); if (problem is not null) Fail(problem); };
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        Accept.IsEnabled = false;
        var problem = await model.OpenBrowserAsync(row, page);
        Accept.IsEnabled = true;
        if (problem is null) Close();
        else Fail(problem);
    }

    private void Fail(string problem)
    {
        Problem.Text = problem;
        Problem.Visibility = Visibility.Visible;
        MainWindow.Announce(Problem);
    }
}
