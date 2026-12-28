using System.Windows;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What is behind the pages of every window.</summary>
internal partial class BackgroundBox : UserControl
{
    /// Replaced by tests, which can't answer a dialog.
    internal Func<string?> AskForPicture { get; set; }

    internal Func<string, bool> Confirm { get; set; }

    public BackgroundBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        Confirm = text => QuestionBox.Asks(Window.GetWindow(this), text, Phrase.Of("Remove picture"));
        AskForPicture = () => new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Choose a picture"), Filter = Phrase.Of("Pictures (*.png, *.jpg, *.jpeg, *.bmp)") + "|*.png;*.jpg;*.jpeg;*.bmp" } is var dialog && dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    private MainModel Model => (MainModel)DataContext;

    private async void ChoosePicture(object sender, RoutedEventArgs e)
    {
        if (AskForPicture() is not { } file) return;
        var taking = Model.ChoosePictureAsync(file);
        SchemeBox.Tell(this, PictureText);
        if (await taking) SchemeBox.Tell(this, PictureText);
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (!Confirm(Phrase.Of("Delete OmniGraft’s copy of the picture?\n\nIt can’t be brought back. The file that you chose isn’t touched, but if you no longer have it, this copy is the last one.\n\nTo only hide the picture, cancel and choose another window background."))) return;
        // The button turns off, and the keyboard would be nowhere.
        if (RemoveButton.IsKeyboardFocused) PictureButton.Focus();
        Model.RemovePicture();
        SchemeBox.Tell(this, PictureText);
    }
}
