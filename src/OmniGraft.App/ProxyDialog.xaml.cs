using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Address, exceptions and sign-in of the person's own proxy. A saved password is never shown again.</summary>
internal partial class ProxyDialog : Window
{
    private readonly MainModel model;
    /// The one that is saved stays, for as long as the address and the name do.
    private bool keeps;
    /// One is saved that can't be read, as after the undo of a restore. It is of no use, and has to be typed again or removed.
    private bool isLost;
    private readonly bool wasLost;
    public bool IsSaved { get; private set; }

    public ProxyDialog(Window? owner, MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        var its = model.Settings;
        (AddressBox.Text, ExceptBox.Text, UserBox.Text) = (its.ProxyAddress, its.ProxyExcept, its.ProxyUser);
        isLost = wasLost = its.ProxyPassword.Length > 0 && !ProxyPassword.IsReadable(its.Internet);
        keeps = its.ProxyPassword.Length > 0 && !isLost;
        ShowPassword();
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && HasChanges;
        Loaded += (_, _) => { AddressBox.Focus(); AddressBox.CaretIndex = AddressBox.Text.Length; };
    }

    private bool HasChanges => PasswordBox.Password.Length > 0 || (AddressBox.Text, ExceptBox.Text, UserBox.Text, keeps, isLost) != (model.Settings.ProxyAddress, model.Settings.ProxyExcept, model.Settings.ProxyUser, model.Settings.ProxyPassword.Length > 0 && !wasLost, wasLost);

    private void ShowPassword()
    {
        PasswordLine.Note = Phrase.Of(isLost ? "The saved one can’t be read on this PC. Type it again, or remove it." : keeps ? "One is saved, and isn’t shown. Leave the box empty to keep it." : "Can be left empty");
        RemoveButton.Visibility = keeps || isLost ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Typed(object sender, RoutedEventArgs e)
    {
        if (PasswordProblem is null) return;
        foreach (var problem in new[] { AddressProblem, ExceptProblem, PasswordProblem }) problem.Visibility = Visibility.Collapsed;
    }

    private void RemovePassword(object sender, RoutedEventArgs e)
    {
        keeps = isLost = false;
        ShowPassword();
        // The button is gone.
        PasswordBox.Focus();
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        var (address, wrong) = OwnProxy.Read(AddressBox.Text);
        if (address is null) { Fail(AddressProblem, AddressBox, wrong!); return; }
        if (OwnProxy.ProblemOfExceptions(ExceptBox.Text) is { } other) { Fail(ExceptProblem, ExceptBox, other); return; }
        var (user, password) = (UserBox.Text.Trim(), PasswordBox.Password);
        if (user.Length == 0 && password.Length > 0) { Fail(PasswordProblem, UserBox, Phrase.Of("Type the name that belongs to the password.")); return; }
        if (isLost && password.Length == 0 && user.Length > 0) { Fail(PasswordProblem, PasswordBox, Phrase.Of("Type the password, or choose Remove the saved password.")); return; }
        var isSame = OwnProxy.Text(address) == model.Settings.ProxyAddress && user == model.Settings.ProxyUser;
        if (keeps && password.Length == 0 && user.Length > 0 && !isSame) { Fail(PasswordProblem, PasswordBox, Phrase.Of("The saved password is only for the address and the name from before. Type it again, or remove it.")); return; }
        model.SaveProxy(address, ExceptBox.Text, user, keeps && password.Length == 0 && user.Length > 0 ? null : password);
        IsSaved = true;
        Close();
    }

    private void Fail(TextBlock place, Control box, string problem)
    {
        (place.Text, place.Visibility) = (problem, Visibility.Visible);
        UpdateLayout();
        box.Focus();
        place.BringIntoView();
        MainWindow.Announce(place);
    }
}
