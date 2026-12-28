using System.Globalization;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Writes a conversation as text or as one web page, which loads nothing and runs nothing.</summary>
internal static class ChatExport
{
    private const string Head = """
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <style>
        :root { color-scheme: light dark }
        body { font: 16px/1.5 "Segoe UI", system-ui, sans-serif; max-width: 52rem; margin: 2rem auto; padding: 0 1rem }
        h1 { font-size: 1.4rem } h2 { font-size: 1rem; margin: 0 }
        time, .about { opacity: .75; font-weight: normal }
        section { padding: .75rem 0 } .prompt { border-left: 4px solid #0a6e8a; padding-left: 1rem }
        pre { font: inherit; white-space: pre-wrap; overflow-wrap: anywhere; margin: .25rem 0 } .code { font: .85rem/1.45 "Cascadia Mono", Consolas, monospace }
        img { max-width: 100% }
        </style>

        """;

    public static bool IsPage(string path) => Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm";
    public static bool IsPicture(string path) => Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);

    /// A name for the file that Windows takes. Without dots, or the end of a title could pass for the kind of file.
    public static string NameFor(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        var name = ChatModel.OneLine(new string(Phrase.Bare(title).Select(c => c == '.' || bad.Contains(c) ? ' ' : c).ToArray()), 60).TrimEnd('…', ' ');
        return name.Length > 0 ? name : "conversation";
    }

    /// Called in Languages.InEnglish, as a file is English in every language.
    /// Read goes through the record once, in order, because looking up each step by itself would unpack a packed file every time. When that
    /// fails, the rest is written as far as it is known. Hands back whether everything was there.
    public static bool Write(TextWriter to, bool page, string title, IReadOnlyList<string> about, IReadOnlyList<StepRow> rows, Action<Func<ChatStep, byte[]?, bool>> read)
    {
        // What is still to come from the record: the rest of a text, or a picture.
        var (awaited, missing, texts, pictures) = (new Dictionary<StepPlace, (int Row, int Text)>(), new int[rows.Count], new Dictionary<(int, int), string>(), new Dictionary<int, byte[]?>());
        for (var i = 0; i < rows.Count; i++)
        {
            if (page && rows[i].IsPicture && awaited.TryAdd(rows[i].Step.Place, (i, -1))) missing[i]++;
            for (var j = 0; j < rows[i].Texts.Count; j++)
                if (rows[i].Texts[j].Step is { IsCut: true, Place: var place } && awaited.TryAdd(place, (i, j))) missing[i]++;
        }

        var (next, writing) = (0, true);
        if (page) to.Write($"{Head}<title>{Html(title)}</title>\n</head>\n<body>\n<h1 {Any}>{Html(title)}</h1>\n{string.Concat(about.Select(a => $"<p class=\"about\">{Html(a)}</p>\n"))}");
        else to.Write(string.Concat(about.Prepend(title).Select(l => l + Environment.NewLine)));
        Go(false);
        try
        {
            if (awaited.Count > 0) read((step, picture) =>
            {
                if (!awaited.Remove(step.Place, out var at)) return true;
                if (at.Text < 0) pictures[at.Row] = picture;
                else texts[at] = step.Text;
                missing[at.Row]--;
                Go(false);
                return awaited.Count > 0;
            });
        }
        // The record can be gone or damaged. A problem with the new file is another matter.
        catch (Exception e) when (e is not OperationCanceledException && !writing) { }
        Go(true);
        if (page) to.Write("</body>\n</html>\n");
        return awaited.Count == 0;

        void Go(bool all)
        {
            writing = true;
            for (; next < rows.Count && (all || missing[next] == 0); next++)
            {
                var row = rows[next];
                var whole = row.Texts.Select((t, i) => !t.Step.IsCut ? t.Step.EnglishText : texts.Remove((next, i), out var text) ? text : null).ToList();
                if (page) WriteSection(to, row, whole, pictures.Remove(next, out var picture) ? picture : null);
                else
                {
                    to.Write($"{Environment.NewLine}{Text(row, whole)}{Environment.NewLine}");
                    if (row.IsPicture) to.Write($"(The picture isn’t in this text.){Environment.NewLine}");
                    if (whole.Contains(null)) to.Write($"({Gone}){Environment.NewLine}");
                }
            }
            writing = false;
        }
    }

    /// What a file says about itself. Called in Languages.InEnglish too.
    public static List<string> About(Account home, string folder, DateTimeOffset start, DateTimeOffset last, string midway, LeftOut without)
    {
        var name = $"{Providers.Label(home.Provider)}: {(home is { IsDefault: true, IsExport: false } ? "Default" : home.Name)}{(home is { IsPlace: true, IsExport: false } ? " (added folder)" : "")}";
        var when = start.Date == last.Date ? last.ToString("D") : $"{start:D} to {last:D}";
        var kinds = new[] { (without.Messages, "messages"), (without.Commands, "commands"), (without.Changes, "file changes"), (without.Pictures, "pictures"), (without.Thinking, "thinking"), (without.OtherVersions, "other versions") }.Where(k => k.Item1).Select(k => k.Item2).ToList();
        return [string.Join(" · ", new[] { name, folder, when }.Where(p => p.Length > 0)),
            .. midway.Length > 0 ? [midway] : Array.Empty<string>(), .. kinds.Count > 0 ? [$"Left out: {string.Join(", ", kinds)}."] : Array.Empty<string>()];
    }
    /// <summary>The kinds of steps that a file doesn't have.</summary>
    internal readonly record struct LeftOut(bool Messages, bool Commands, bool Changes, bool Pictures, bool Thinking, bool OtherVersions);

    private const string Gone = "The rest isn’t on the PC any more.";
    /// In the window’s language in a picture of the steps, and in English in a file.
    private static string NoPicture => Phrase.Of("This picture can’t be shown.");
    private static string Failed => Phrase.Of("Failed", "a step");
    /// A conversation can be in any language, and OmniGraft doesn't know which.
    private const string Any = "lang=\"\" dir=\"auto\"";

    /// One step as text, to copy it or for a file. A part that is gone keeps its beginning.
    public static string Text(StepRow row, IReadOnlyList<string?> whole) =>
        string.Join("\n", whole.Select((t, i) => t ?? (Phrase.IsInEnglish ? row.Texts[i].Step.EnglishText : row.Texts[i].Step.Text) + "…")
            .Prepend(string.Join(", ", new[] { Phrase.Bare(row.Who), row.Time, row.Failed ? Phrase.Bare(Failed) : "" }.Where(t => t.Length > 0)))).ReplaceLineEndings();

    private static void WriteSection(TextWriter to, StepRow row, IReadOnlyList<string?> whole, byte[]? picture)
    {
        to.Write($"<section{(row.IsPrompt ? " class=\"prompt\"" : "")}>\n<h2>{Html(row.Who)}{(row.Time.Length > 0 ? $" <time>{Html(row.Time)}</time>" : "")}{(row.Failed ? $" {Failed}" : "")}</h2>\n");
        if (row.IsPicture)
            to.Write(picture is not null && TypeOf(picture) is { } type ? $"<img alt=\"{Html(row.Who)}\" src=\"data:{type};base64,{Convert.ToBase64String(picture)}\">\n" : $"<p>{NoPicture}</p>\n");
        for (var i = 0; i < row.Texts.Count; i++)
        {
            var (text, all) = (row.Texts[i], whole[i] ?? row.Texts[i].Step.EnglishText + "…");
            // A line break right after the tag would be left out.
            var pre = $"<pre {Any}{(text.IsCode ? " class=\"code\"" : "")}>\n{Html(all)}</pre>";
            // As in the window, a long one is closed at first.
            to.Write(text.HasMore ? $"<details><summary>{text.Label}, {(whole[i] is null ? "cut off" : $"{all.Length.ToString("N0", CultureInfo.CurrentCulture)} characters")}</summary>{pre}</details>\n" : pre + "\n");
            if (whole[i] is null) to.Write($"<p>{Gone}</p>\n");
        }
        to.Write("</section>\n");
    }

    private static string Html(string text) => WebUtility.HtmlEncode(text);

    /// Goes by the bytes, because a page must not get anything else as a picture.
    private static string? TypeOf(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
        : bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : bytes.StartsWith("BM"u8) ? "image/bmp"
        : bytes.StartsWith("GIF8"u8) ? "image/gif"
        : bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8) ? "image/webp" : null;

    internal const double PictureWidth = 760, HighestPicture = 8000;

    /// The steps as they look in the window, or null when they are too much for one picture. Colours come from the window.
    public static BitmapSource? Draw(FrameworkElement window, IEnumerable<(StepRow Row, BitmapSource? Picture, int Width)> steps)
    {
        var (text, quiet) = ((Brush)window.FindResource("TextFillColorPrimaryBrush"), (Brush)window.FindResource("TextFillColorSecondaryBrush"));
        var card = new StackPanel { Margin = new(24, 12, 24, 20) };
        foreach (var (row, picture, width) in steps)
        {
            var head = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = text, Margin = new(0, 12, 0, 2) };
            head.Inlines.Add(new Run(row.Who) { FontWeight = FontWeights.SemiBold });
            head.Inlines.Add(new Run($"  {row.Time}{(row.Failed ? $"  {Failed}" : "")}") { Foreground = quiet });
            card.Children.Add(head);
            foreach (var part in row.Texts)
            {
                var shown = part.IsOpen ? part.Whole : part.Short;
                if (shown.Length > 100_000) return null;
                var block = new TextBlock { Text = shown, TextWrapping = TextWrapping.Wrap, Foreground = part.IsResult ? quiet : text, Margin = new(0, 2, 0, 0) };
                if (part.IsCode) (block.FontFamily, block.FontSize) = (new("Cascadia Mono, Consolas"), 12);
                card.Children.Add(block);
            }
            if (row.IsPicture && picture is null) card.Children.Add(new TextBlock { Text = NoPicture, Foreground = quiet });
            if (picture is not null) card.Children.Add(new Image { Source = picture, MaxWidth = Math.Min(width, ChatModel.SmallWidth), MaxHeight = ChatModel.SmallHeight, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 4, 0, 0) });
        }
        var page = new Border { Child = card, Width = PictureWidth, Background = (Brush)window.FindResource("SolidBackgroundFillColorBaseBrush") };
        TextElement.SetFontFamily(page, TextElement.GetFontFamily(window));
        TextElement.SetFontSize(page, 14);
        page.Measure(new(PictureWidth, double.PositiveInfinity));
        if (page.DesiredSize.Height > HighestPicture) return null;
        page.Arrange(new(page.DesiredSize));
        page.UpdateLayout();
        // Straight from the page. By way of a brush, as Picture.Render does it, WPF draws a high one small and blows it up.
        const int sharpness = 2;
        var bitmap = new RenderTargetBitmap((int)(page.ActualWidth * sharpness), (int)(page.ActualHeight * sharpness), 96 * sharpness, 96 * sharpness, PixelFormats.Pbgra32);
        bitmap.Render(page);
        return bitmap;
    }
}
