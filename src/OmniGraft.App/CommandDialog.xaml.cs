using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Chooses the person's own program for limit events. This window is the only place where that can be done.</summary>
internal partial class CommandDialog : Window
{
    private readonly MainModel model;
    private bool trying;

    public CommandDialog(MainModel model)
    {
        this.model = model;
        DataContext = model;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        // Not bound: each refresh tells every binding to read its value again, which would take away what is being typed.
        (ProgramBox.Text, ArgumentsBox.Text) = (model.CommandProgram, model.CommandArguments);
        _ = model.LookForCommandAsync();
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = $"{Phrase.Of("Program (*.exe)")}|*.exe" };
        if (dialog.ShowDialog(this) != true) return;
        ProgramBox.Text = dialog.FileName;
        Save();
    }

    private void Save(object sender, RoutedEventArgs e) => Save();

    private void Save()
    {
        (model.CommandProgram, model.CommandArguments) = (ProgramBox.Text, ArgumentsBox.Text);
        if (ProgramBox.Text != model.CommandProgram) ProgramBox.Text = model.CommandProgram;
        if (ArgumentsBox.Text.ReplaceLineEndings("\n") != model.CommandArguments) ArgumentsBox.Text = model.CommandArguments;
    }

    /// The button stays on while the program runs: turned off, it would lose the keyboard, and the next Enter would close the window.
    private async void Try(object sender, RoutedEventArgs e)
    {
        if (trying) return;
        trying = true;
        Save();
        try
        {
            var run = model.TryCommandAsync();
            MainWindow.Announce(State);
            await run;
        }
        finally { trying = false; }
        MainWindow.Announce(State);
    }

    /// Enter and Escape close the window without leaving the box, which would lose what is in it.
    protected override void OnClosing(CancelEventArgs e)
    {
        Save();
        base.OnClosing(e);
    }
}
