using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>What the dialog asks, and what it means.</summary>
internal sealed record DeleteQuestion(string Title, string Question, string Meaning, bool HasNames);

/// <summary>Asks before caches or OmniGraft's own files are deleted: which, how much, and what it means. Lines that are only shown stand below those with a box.</summary>
internal partial class CachesDialog : Window, IWritesNames
{
    public static readonly DeleteQuestion Caches = new("Delete caches", "Delete the caches of these accounts?",
        "The apps make them again, so the next start and the first pages take longer. Sign-ins, conversations, settings and extensions stay. Caches are deleted for good and don’t go into the Recycle Bin.", true),
        Own = new("OmniGraft’s own files", "What OmniGraft keeps on this PC",
        "Logs and leftovers can be deleted, for good and without the Recycle Bin. Everything else stays, as it can be the only copy.", false);

    private readonly IReadOnlyList<DeleteLine> lines;
    private readonly DeleteQuestion about;
    /// The question about accounts is about those it names, so it goes with them.
    public bool StaysOpen => !about.HasNames;

    public CachesDialog(DeleteQuestion about, IReadOnlyList<DeleteLine> lines)
    {
        (this.about, this.lines) = (about, lines);
        InitializeComponent();
        (Title, Question.Text, Meaning.Text) = (about.Title, about.Question, about.Meaning);
        var (shown, canGo) = (lines.Where(l => l.IsOnlyShown).ToList(), lines.Where(l => !l.IsOnlyShown).ToList());
        (List.ItemsSource, StaysList.ItemsSource) = (canGo, shown);
        if (shown.Count > 0)
        {
            Stays.Visibility = Visibility.Visible;
            // Nothing in those lines takes the keyboard, so the list does, to be moved with it.
            Scroller.Focusable = true;
            if (canGo.Count > 0) CanGo.Visibility = Visibility.Visible;
            else (Accept.Visibility, Cancel.Content) = (Visibility.Collapsed, "Close");
        }
        Count(this, new());
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(460 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        Loaded += (_, _) => Cancel.Focus();
        SizeChanged += (_, _) => OnScreen.Keep(this);
    }

    private void Count(object sender, RoutedEventArgs e)
    {
        var chosen = lines.Where(l => l.Chosen).Sum(l => l.Bytes);
        Accept.IsEnabled = chosen > 0;
        Accept.Content = chosen > 0 ? $"Delete {StorageModel.Size(chosen)}" : "Delete";
    }

    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
