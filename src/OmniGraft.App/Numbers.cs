using System.Globalization;
using System.Text.RegularExpressions;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The marks in numbers: first the one between thousands, then the one before decimals.</summary>
internal enum NumberForm { Windows, CommaPoint, PointComma, SpaceComma, ApostrophePoint }

/// <summary>A number as it was typed. Neither value is there when it isn't one. When it could be two, Unclear says so, and how to type each.</summary>
internal sealed record TypedNumber(double? Value, decimal? Exact, string Unclear = "");

/// <summary>Every number with a mark in it that the app shows goes through here, so that one choice holds for all of them. Files and the omnigraft command have a form of their own, which never changes.</summary>
internal static partial class Numbers
{
    private static NumberForm choice;
    private static readonly Dictionary<NumberForm, NumberFormatInfo> forms = new()
    {
        [NumberForm.CommaPoint] = Form(",", "."), [NumberForm.PointComma] = Form(".", ","),
        // A space that never ends a line.
        [NumberForm.SpaceComma] = Form("\u00a0", ","), [NumberForm.ApostrophePoint] = Form("’", "."),
    };

    /// What the person chose. MainModel sets it.
    public static NumberForm Choice
    {
        get => choice;
        set => (choice, MessageNumbers.Chosen) = (value, forms.GetValueOrDefault(value));
    }

    public static NumberFormatInfo Of(CultureInfo? culture = null) => forms.GetValueOrDefault(choice) ?? (culture ?? CultureInfo.CurrentCulture).NumberFormat;

    /// How many of something, with marks between thousands.
    public static string Count(double count) => count.ToString("N0", Of());

    /// A price as one would type it.
    public static string Example(double number) => number.ToString("0.00", Of());

    /// For a box that is filled in, so that what stands there is read as the same number. With one mark for both, three decimals could be thousands, and get a zero more.
    public static string ToType(IFormattable number)
    {
        var text = number.ToString("0.############", Of());
        return Read(text).Unclear.Length > 0 ? text + "0" : text;
    }

    /// For the list of choices: what a number looks like in this form.
    public static string Sample(NumberForm form) => 1234.56.ToString("N2", forms.GetValueOrDefault(form) ?? CultureInfo.CurrentCulture.NumberFormat);

    /// Reads a number the way numbers are shown, also with the marks between thousands. A comma or a point that others read the other way round would be wrong by a thousand times, so that is asked about and not guessed.
    public static TypedNumber Read(string text, NumberFormatInfo form)
    {
        var (thousands, point) = (Plain(form.NumberGroupSeparator), Plain(form.NumberDecimalSeparator));
        var typed = Plain(text).Trim();
        var plain = "";
        // Windows has a language, and lets a person choose, the same mark for both. One more digit then tells them apart.
        var isSame = thousands == point;
        if (isSame && Regex.IsMatch(typed, $@"^[1-9][0-9]{{0,2}}{Regex.Escape(point)}[0-9]{{3}}$")) return Unclear(typed.Replace(point, ""));
        if (IsPlain(typed, point)) plain = typed.Replace(point, ".");
        else if (thousands.Length > 0 && !isSame && IsGrouped(typed, thousands, point, form.NumberGroupSizes))
        {
            plain = typed.Replace(thousands, "").Replace(point, ".");
            if (thousands is "," or "." && typed.IndexOf(thousands) == typed.LastIndexOf(thousands) && !typed.Contains(point)) return Unclear(plain);
        }
        // Many keyboards have only a point, also where a language writes something else.
        else if (thousands != "." && IsPlain(typed, "."))
        {
            if (LooksGrouped().IsMatch(typed)) return Unclear(typed.Replace(".", ""));
            plain = typed;
        }
        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        return new(double.TryParse(plain, style, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null,
            decimal.TryParse(plain, style, CultureInfo.InvariantCulture, out var exact) ? exact : null);

        TypedNumber Unclear(string whole)
        {
            var parted = $"{whole[..^3]}{form.NumberDecimalSeparator}{whole[^3..]}{(isSame ? "0" : "")}";
            return new(null, null, Phrase.Of($"“{typed}” can be read in two ways. Type {whole} or {parted}."));
        }
    }

    public static TypedNumber Read(string text, CultureInfo? culture = null) => Read(text, Of(culture));

    /// Nobody can tell one space or apostrophe from another.
    private static string Plain(string text) => text.Replace('\u00a0', ' ').Replace('\u202f', ' ').Replace('\u2009', ' ').Replace('’', '\'');

    private static bool IsPlain(string text, string point) => Regex.IsMatch(text, $@"^(?=.*[0-9])[0-9]*({Regex.Escape(point)}[0-9]*)?$");

    /// The last group has three digits everywhere, and those before it two in India.
    private static bool IsGrouped(string text, string thousands, string point, int[] sizes) =>
        Regex.IsMatch(text, $@"^[1-9][0-9]{{0,2}}({Regex.Escape(thousands)}[0-9]{{{(sizes.Length > 1 && sizes[1] > 0 ? sizes[1] : 3)}}})*{Regex.Escape(thousands)}[0-9]{{3}}({Regex.Escape(point)}[0-9]*)?$");

    [GeneratedRegex(@"^[1-9][0-9]{0,2}\.[0-9]{3}$")]
    private static partial Regex LooksGrouped();

    private static NumberFormatInfo Form(string thousands, string point)
    {
        var form = (NumberFormatInfo)NumberFormatInfo.InvariantInfo.Clone();
        (form.NumberGroupSeparator, form.CurrencyGroupSeparator, form.PercentGroupSeparator) = (thousands, thousands, thousands);
        (form.NumberDecimalSeparator, form.CurrencyDecimalSeparator, form.PercentDecimalSeparator) = (point, point, point);
        return NumberFormatInfo.ReadOnly(form);
    }
}
