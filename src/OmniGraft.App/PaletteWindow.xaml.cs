using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A box to type where to go or what to do. The line that was chosen is done by whoever opened it, once it is closed.</summary>
internal partial class PaletteWindow : Window
{
    private readonly PaletteLines lines;
    private readonly FindList found;
    private bool isLooking;

    public PaletteWindow(PaletteLines lines)
    {
        this.lines = lines;
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        (Width, Height) = (Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width), Math.Min(520 * TextSize.Scale, SystemParameters.WorkArea.Height));
        found = new(Box, List, Take);
        ContentRendered += (_, _) => found.Tell();
        // Hiding them closes this window, as it does every other one over the main window.
        void Again() => Look();
        lines.NamesChanged += Again;
        Closed += (_, _) => lines.NamesChanged -= Again;
        PreviewKeyDown += (_, e) =>
        {
            var action = lines.Keys.Pressed(e);
            if (action == KeyAction.Names) { e.Handled = true; if (!e.IsRepeat) lines.SwitchNames(); return; }
            // The keys that opened it close it as well.
            if (e.Key != Key.Escape && !(action == KeyAction.Palette && !e.IsRepeat)) return;
            e.Handled = true;
            Close();
        };
        Look();
    }

    public FoundLine? Chosen { get; private set; }

    private void Typed(object sender, TextChangedEventArgs e) => Look();

    /// Closes for something that can be done. When its account is gone or has changed, it says so and shows what there is now.
    private async void Take(FoundLine line)
    {
        if (isLooking) return;
        if (line.Look is { } look)
        {
            isLooking = true;
            var problem = await look();
            isLooking = false;
            if (!IsVisible) return;
            if (problem.Length > 0) { Look(problem); return; }
        }
        Chosen = line;
        Close();
    }

    private void Look(string problem = "")
    {
        // The box says it is empty before the rest of the window is made.
        if (found is null) return;
        var text = Box.Text.Trim();
        var (fits, count) = lines.For(text);
        Hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Note.Text = problem.Length > 0 ? problem : text.Length > 0 && count == 0 ? Phrase.Of($"Nothing fits “{text}”. Try the name of a page, a setting or an account, or a word such as “refresh”.") : "";
        Note.Visibility = Note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var said = Note.Text.Length > 0 ? Note.Text : text.Length == 0 ? "" : Phrase.Count(count, $"1 fits.", $"{Numbers.Count(count):count} fit.")
            + (count > PaletteLines.Most ? " " + Phrase.Count(PaletteLines.Most, $"The first one is listed.", $"The first {Numbers.Count(PaletteLines.Most):count} are listed.") : "");
        // When it opens, this comes before a screen reader has heard of the box.
        found.Show(fits, IsVisible ? said : null);
    }
}
