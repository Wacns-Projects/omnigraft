using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>An icon as it is by the clock now, on the colour of the taskbar, and what it says in words.</summary>
internal sealed record TrayPreview(ImageSource Picture, Brush Back, string Words)
{
    public override string ToString() => Words;
}

/// <summary>What the icon by the clock shows of the limits, and how, with a picture of it.</summary>
internal partial class TrayIconBox : UserControl
{
    private MainModel? followed;

    public TrayIconBox()
    {
        InitializeComponent();
        Languages.Dress(this);
        // A page that isn't on screen isn't kept alive for this.
        IsVisibleChanged += (_, _) => Follow(IsVisible ? DataContext as MainModel : null);
    }

    private void Follow(MainModel? model)
    {
        if (followed is not null) followed.UsageShown -= Update;
        followed = model;
        if (model is null) return;
        model.UsageShown += Update;
        Update();
    }

    private void Update()
    {
        if (followed is not { } model) return;
        Offer(model);
        AccountsLine.Note = model.TrayAccounts.Count == 0 ? Phrase.Of($"The first in the list, at most {MainModel.MostTrayIcons}, unless you choose others") : Phrase.Of($"At most {MainModel.MostTrayIcons}");
        PreviewLine.Note = !model.HasSeveralIcons ? "" : Phrase.Of("Windows puts new icons behind the arrow beside the clock. Drag them from there onto the taskbar to keep them in sight.");
        var ink = TrayInk.Now;
        var back = new SolidColorBrush(Color.FromRgb(ink.Back.R, ink.Back.G, ink.Back.B));
        // As many pixels as it gets here, so that it isn't blurred.
        var side = (int)Math.Round(16 * VisualTreeHelper.GetDpi(this).DpiScaleX * TextSize.Scale);
        Preview.ItemsSource = model.TrayIcons.Select(i => new TrayPreview(Picture(i, ink, side), back, (i.IsLogo ? (Phrase.Of("The OmniGraft logo.") + " " + i.Words).Trim() : i.Words) + (i.HasDot ? "\n" + Phrase.Of($"The dot: {model.UpdateHint}") : ""))).ToList();
    }

    /// Also for the search of Settings, which looks at them while this isn't on screen.
    internal void Offer(MainModel model)
    {
        Offer(LimitChoice, model.TrayLimitChoices);
        Offer(StyleChoice, model.TrayStyles);
    }

    /// Only when they changed, or a list that is open would close.
    private static void Offer<T>(ComboBox box, IReadOnlyList<Choice<T>> choices)
    {
        if (box.ItemsSource is IReadOnlyList<Choice<T>> old && old.SequenceEqual(choices)) return;
        box.ItemsSource = choices;
        box.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateTarget();
    }

    private static BitmapSource Picture(TrayIcon icon, TrayInk ink, int side)
    {
        using var drawn = icon.IsLogo ? Logo(side) : TrayPicture.Paint(icon, ink, new(side, side));
        if (icon is { IsLogo: true, HasDot: true }) TrayPicture.AddDot(drawn, ink);
        // Through a file in memory, so that there is no handle to give back.
        using var file = new MemoryStream();
        drawn.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        file.Position = 0;
        return BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    private static System.Drawing.Bitmap Logo(int side)
    {
        using var file = Application.GetResourceStream(new Uri("pack://application:,,,/OmniGraft;component/Assets/OmniGraft.ico")).Stream;
        using var icon = new System.Drawing.Icon(file, new System.Drawing.Size(side, side));
        return icon.ToBitmap();
    }

    private void ChooseAccounts(object sender, RoutedEventArgs e)
    {
        if (followed is { } model) new TrayAccountsDialog(model) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
