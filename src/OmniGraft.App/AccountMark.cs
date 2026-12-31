using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The square of an account, the same everywhere: the colour of the square is the app, the sign on it the account, and a stripe under it the
/// colour the person chose for the account. A picture that was chosen stands in place of the sign. For anything with Provider, Letter, Colour and Picture. The name always stands beside it.</summary>
internal sealed class AccountMark : Grid
{
    public static readonly DependencyProperty SideProperty = DependencyProperty.Register(nameof(Side), typeof(double), typeof(AccountMark), new(32.0, Changed));
    public static readonly DependencyProperty ProviderProperty = DependencyProperty.Register(nameof(AccountRow.Provider), typeof(Provider?), typeof(AccountMark), new(null, Changed));
    public static readonly DependencyProperty HasAppProperty = DependencyProperty.Register(nameof(HasApp), typeof(bool), typeof(AccountMark), new(true, Changed));
    public static readonly DependencyProperty LetterProperty = DependencyProperty.Register(nameof(AccountRow.Letter), typeof(string), typeof(AccountMark), new("", Changed));
    public static readonly DependencyProperty ColourProperty = DependencyProperty.Register(nameof(AccountRow.Colour), typeof(string), typeof(AccountMark), new(null, Changed));
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(nameof(AccountRow.Picture), typeof(string), typeof(AccountMark), new(null, Changed));
    private static readonly DependencyProperty ShowsColoursProperty = DependencyProperty.Register("ShowsColours", typeof(bool), typeof(AccountMark), new(true, Changed));

    private const double Gap = 2;
    private readonly TextBlock sign = new() { FontWeight = FontWeights.SemiBold };
    private readonly Border tile = new() { VerticalAlignment = VerticalAlignment.Top }, stripe = new() { VerticalAlignment = VerticalAlignment.Bottom };

    public AccountMark()
    {
        // Two wide signs are made smaller, never cut.
        tile.Child = new Viewbox { Child = sign, StretchDirection = StretchDirection.DownOnly, Margin = new(2, 0, 2, 0) };
        Children.Add(tile);
        Children.Add(stripe);
        SetBinding(ProviderProperty, new Binding(nameof(AccountRow.Provider)));
        SetBinding(LetterProperty, new Binding(nameof(AccountRow.Letter)));
        SetBinding(ColourProperty, new Binding(nameof(AccountRow.Colour)));
        SetBinding(PictureProperty, new Binding(nameof(AccountRow.Picture)));
        SetResourceReference(ShowsColoursProperty, AppColours.ShowsAccounts);
        Draw();
    }

    public double Side { get => (double)GetValue(SideProperty); set => SetValue(SideProperty, value); }
    /// Without one, there is no app's colour either.
    public bool HasApp { get => (bool)GetValue(HasAppProperty); set => SetValue(HasAppProperty, value); }
    internal string Sign => sign.Text;
    internal bool ShowsPicture => tile.Background is ImageBrush;
    /// The colour of the stripe, or null for none.
    internal string? Stripe => stripe.Visibility == Visibility.Visible ? (string?)GetValue(ColourProperty) : null;

    /// Those to choose from, by the names that are saved.
    internal static IEnumerable<Choice<string>> Colours => AccountMarks.Colours.Select(c => new Choice<string>(c, c switch
    {
        AccountMarks.Ochre => Phrase.Of("Ochre"), AccountMarks.Green => Phrase.Of("Green"), AccountMarks.Teal => Phrase.Of("Teal"), AccountMarks.Blue => Phrase.Of("Blue"),
        AccountMarks.Violet => Phrase.Of("Violet"), AccountMarks.Pink => Phrase.Of("Pink"), _ => c,
    }));

    /// Its own initials, or the first sign of its name. What is shown comes from HiddenNames.
    public static string LetterOf(Account account) => account.Initials ?? (account.IsDefault || account.Name.Length == 0 ? "D" : First(account.Name));
    public static string First(string text) => text.Length == 0 ? "?" : StringInfo.GetNextTextElement(text).ToUpper(CultureInfo.CurrentCulture);

    /// Read once, as a file never changes under its name. Large lists show the same few.
    private static readonly Dictionary<string, BitmapSource?> read = new(StringComparer.OrdinalIgnoreCase);

    private static BitmapSource? PictureIn(string? file)
    {
        if (file is null) return null;
        lock (read)
        {
            if (read.TryGetValue(file, out var had)) return had;
            BitmapImage? made = new();
            try
            {
                made.BeginInit();
                (made.CacheOption, made.DecodePixelWidth, made.UriSource) = (BitmapCacheOption.OnLoad, 96, new(file));
                made.EndInit();
                made.Freeze();
            }
            // Then the square has the letter.
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or NotSupportedException or UriFormatException or ArgumentException or System.IO.FileFormatException or System.Runtime.InteropServices.COMException) { return null; }
            return read[file] = made;
        }
    }

    private static void Changed(DependencyObject mark, DependencyPropertyChangedEventArgs e) => ((AccountMark)mark).Draw();

    private void Draw()
    {
        var (side, colour) = (Side, AccountMarks.Colour((string?)GetValue(ColourProperty)));
        var isStriped = colour is not null && (bool)GetValue(ShowsColoursProperty);
        var (round, thick) = (side / 4, Math.Max(4, Math.Round(side / 7)));
        (Width, Height, sign.Text, sign.FontSize) = (side, side, (string?)GetValue(LetterProperty) ?? "", side < 32 ? 12 : 14);
        (tile.Height, tile.CornerRadius) = isStriped ? (side - thick - Gap, new CornerRadius(round, round, 1, 1)) : (side, new CornerRadius(round));
        (stripe.Height, stripe.CornerRadius, stripe.Visibility) = (thick, new(1, 1, thick, thick), isStriped ? Visibility.Visible : Visibility.Collapsed);
        if (isStriped) stripe.SetResourceReference(Border.BackgroundProperty, AppColours.KeyOf(colour!));
        var app = HasApp ? (Provider?)GetValue(ProviderProperty) : null;
        tile.SetResourceReference(Border.BackgroundProperty, app is { } its ? AppColours.KeyOf(its) : "SubtleFillColorSecondaryBrush");
        tile.SetResourceReference(Border.BorderBrushProperty, "ControlStrongStrokeColorDefaultBrush");
        tile.BorderThickness = new(app is null ? 1 : 0);
        sign.Visibility = Visibility.Visible;
        if (PictureIn((string?)GetValue(PictureProperty)) is { } picture)
        {
            tile.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
            // The app's colour stays as a frame, as the square says which app it is.
            if (app is { } known) tile.SetResourceReference(Border.BorderBrushProperty, AppColours.KeyOf(known));
            tile.BorderThickness = new(app is null ? 1 : 2);
            sign.Visibility = Visibility.Hidden;
        }
        sign.SetResourceReference(TextBlock.ForegroundProperty, app is null ? "TextFillColorPrimaryBrush" : "OnAppBrush");
    }
}

/// <summary>One of the colours beside its name in a list. Nothing for a word that is none of them, and the same room, so that the words stand under each other.</summary>
internal sealed class ColourStripe : Border
{
    public static readonly DependencyProperty ColourProperty = DependencyProperty.Register(nameof(Colour), typeof(string), typeof(ColourStripe), new(null, (its, e) =>
    {
        if (AccountMarks.Colour((string?)e.NewValue) is { } known) ((ColourStripe)its).SetResourceReference(BackgroundProperty, AppColours.KeyOf(known));
        else ((ColourStripe)its).ClearValue(BackgroundProperty);
    }));

    public ColourStripe()
    {
        (Width, Height, CornerRadius, Margin, VerticalAlignment) = (20, 6, new(1, 1, 3, 3), new(0, 0, 10, 0), VerticalAlignment.Center);
    }

    public string? Colour { get => (string?)GetValue(ColourProperty); set => SetValue(ColourProperty, value); }
}
