using System.Globalization;
using System.Text;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Something that was found by typing: a page, a setting, or something to do.</summary>
internal sealed record FoundLine(string Icon, string Name, string Place, Action Go)
{
    /// Why it was found, when neither the name nor the place says so.
    public string Why { get; init; } = "";
    /// The keys that do the same, in words.
    public string Keys { get; init; } = "";
    /// Comes after everything that fits as well, because it ends OmniGraft.
    public bool IsLast { get; init; }
    /// Needs nothing of the main window, so it doesn't come to the front for it.
    public bool IsAnywhere { get; init; }
    /// What is about something that can be gone or changed meanwhile looks again before it is done. Says what is wrong, or nothing.
    public Func<Task<string>>? Look { get; init; }
    public string Spoken => string.Join(Phrase.Comma, new[] { Name, Place.Replace(" › ", Phrase.Comma), Why, Keys }.Where(t => t.Length > 0));
    public override string ToString() => Spoken;
}

/// <summary>Compares what a person types with the words of what there is.</summary>
internal static class TypedWords
{
    /// In small letters and without accents, so that neither has to be typed.
    public static IReadOnlyList<string> Of(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c)) word.Append(char.ToLowerInvariant(c));
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && word.Length > 0) { words.Add(word.ToString()); word.Clear(); }
        }
        if (word.Length > 0) words.Add(word.ToString());
        return words;
    }

    /// How well the parts fit, less being better, or null when a word is in none of them. The first part counts most.
    public static int? Rank(IReadOnlyList<string> typed, params IReadOnlyList<string> parts)
    {
        if (typed.Count == 0) return null;
        var all = parts.Select(Of).ToList();
        var sum = 0;
        foreach (var word in typed)
        {
            var at = all.FindIndex(p => p.Any(w => Begins(w, word)));
            // Inside a word, one or two letters would be nearly everywhere.
            var inside = word.Length < 3 ? -1 : all.FindIndex(p => p.Any(w => w.Contains(word, StringComparison.Ordinal)));
            if (at < 0 && inside < 0) return null;
            sum += at < 0 ? 2 * inside + 1 : inside < 0 ? 2 * at : Math.Min(2 * at, 2 * inside + 1);
        }
        return sum;
    }

    /// The first of them that has the word.
    public static string? With(string word, IEnumerable<string> texts) => texts.FirstOrDefault(t => Rank([word], t) is not null);

    /// “sounds” finds “sound” too.
    private static bool Begins(string word, string typed) => word.StartsWith(typed, StringComparison.Ordinal) || typed.Length > 3 && typed[^1] == 's' && word.StartsWith(typed[..^1], StringComparison.Ordinal);
}

/// <summary>A box to type in, and the list of what fits below it. The keyboard stays in the box while the arrows go through the list.</summary>
internal sealed class FindList
{
    private readonly TextBox box;
    private readonly ListBox list;
    private readonly Action<FoundLine> go;
    /// Where Enter was pressed. It counts when it is let go, or holding it would also answer a question that comes next.
    private object? pressed;

    public FindList(TextBox box, ListBox list, Action<FoundLine> go)
    {
        (this.box, this.list, this.go) = (box, list, go);
        box.PreviewKeyDown += BoxKey;
        foreach (var part in new Control[] { box, list })
        {
            part.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || !list.IsVisible || list.Items.Count == 0) return;
                e.Handled = true;
                if (!e.IsRepeat) pressed = list.SelectedItem;
            };
            part.PreviewKeyUp += (_, e) =>
            {
                if (e.Key != Key.Enter || pressed is not FoundLine line) return;
                (e.Handled, pressed) = (true, null);
                if (ReferenceEquals(list.SelectedItem, line)) go(line);
            };
            part.LostKeyboardFocus += (_, _) => pressed = null;
        }
        list.PreviewMouseLeftButtonUp += (_, e) => { if (LineAt(e.OriginalSource as System.Windows.DependencyObject) is { } line) { e.Handled = true; go(line); } };
    }

    /// Said is what a screen reader hears before the chosen line. Null before there is anything to hear.
    public void Show(IReadOnlyList<FoundLine> lines, string? said)
    {
        list.ItemsSource = lines;
        list.SelectedIndex = lines.Count > 0 ? 0 : -1;
        if (lines.Count > 0) list.ScrollIntoView(lines[0]);
        if (said is not null) Tell(said);
    }

    /// The keyboard is in the box, so nothing else would say which line Enter does.
    public void Tell(string before = "")
    {
        var text = $"{before} {(list.SelectedItem as FoundLine)?.Spoken}".Trim();
        if (text.Length > 0) MainWindow.Tell(box, text);
    }

    private void BoxKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || !list.IsVisible || list.Items.Count == 0) return;
        const int page = 6;
        if (e.Key is not (Key.Down or Key.Up or Key.PageDown or Key.PageUp)) return;
        e.Handled = true;
        list.SelectedIndex = Math.Clamp(list.SelectedIndex + e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => page, _ => -page }, 0, list.Items.Count - 1);
        list.ScrollIntoView(list.SelectedItem);
        Tell();
    }

    /// The scroll bar is in the list too, but is no line.
    private FoundLine? LineAt(System.Windows.DependencyObject? part)
    {
        for (; part is not null && part != list; part = part is Visual ? VisualTreeHelper.GetParent(part) : System.Windows.LogicalTreeHelper.GetParent(part))
            if (part is ListBoxItem item) return item.DataContext as FoundLine;
        return null;
    }
}
