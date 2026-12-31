using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The square, the tags, the note and how the usage of one account is checked.</summary>
internal partial class DetailsDialog : Window
{
    private readonly MainModel model;
    private readonly AccountRow row;
    /// Those that are saved, and those the box was last filled with.
    private IReadOnlyList<string> saved, filled;
    private bool isReading;
    /// As the person saw it, so that only what they changed is saved. The marks may not have been read.
    private Account shown;


    public DetailsDialog(Window? owner, MainModel model, AccountRow row)
    {
        (this.model, this.row) = (model, row);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = Phrase.Of($"Details of {row.FullName}");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(420 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        shown = row.Account;
        saved = filled = row.Account.Tags;
        Fill(saved);
        Lock(true);
        NoteBox.Text = row.Account.Note ?? "";
        ColourChoice.SelectedValuePath = nameof(Choice<string>.Key);
        ColourChoice.ItemsSource = AccountMark.Colours.Prepend(new("", Phrase.Of("None", "a colour"))).ToList();
        ColourChoice.SelectedValue = row.Account.Colour ?? "";
        InitialsBox.Text = row.Account.Initials ?? "";
        picture = row.Account.Picture;
        AskForPicture = () => new Microsoft.Win32.OpenFileDialog { Title = Phrase.Of("Choose a picture"), Filter = Phrase.Of("Pictures (*.png, *.jpg, *.jpeg, *.bmp)") + "|*.png;*.jpg;*.jpeg;*.bmp" } is var files && files.ShowDialog(this) == true ? files.FileName : null;
        ShowMark();
        ChecksUsage.IsChecked = !row.Account.Paused;
        PaceChoice.ItemsSource = Settings.RefreshChoices.Select(m => new Choice<string>($"{m}", Paces.Text(m))).Prepend(new("", Phrase.Of("Like the others"))).ToList();
        PaceChoice.SelectedValue = $"{model.OwnPaceOf(row)}";
        if (!row.HasReadableLimits) UsageHeading.Visibility = ChecksUsage.Visibility = Pace.Visibility = Visibility.Collapsed;
        Source.Visibility = row.Account is { Provider: Provider.Claude, LimitsOnly: false } ? Visibility.Visible : Visibility.Collapsed;
        SourceChoice.SelectedValue = LimitSource.Known(row.Account.ReadFrom) ?? "";
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && HasChanges;
        Loaded += async (_, _) => { TagsBox.Focus(); TagsBox.CaretIndex = TagsBox.Text.Length; await ReadTagsAsync(); };
        // The person may have been to the file meanwhile.
        Activated += async (_, _) => { if (TagsProblem.IsVisible) await ReadTagsAsync(); };
    }

    private bool HasChanges => !Accept.IsEnabled || !Typed.SequenceEqual(saved) || NoteBox.Text != (shown.Note ?? "") || InitialsBox.Text != (shown.Initials ?? "") || Colour != shown.Colour || picture != shown.Picture
        || PaceChoice.SelectedValue as string != $"{model.OwnPaceOf(row)}" || ChecksUsage.IsChecked == shown.Paused || SourceChoice.SelectedValue as string != (LimitSource.Known(shown.ReadFrom) ?? "");

    private string? Colour => AccountMarks.Colour(ColourChoice.SelectedValue as string);
    private void ShowMark(object sender, RoutedEventArgs e) => ShowMark();
    private void ShowMark()
    {
        Preview.DataContext = new { row.Provider, Letter = AccountMark.LetterOf(row.Account with { Initials = AccountMarks.Initials(InitialsBox.Text) }), Colour, Picture = picture };
        RemovePicture.IsEnabled = picture is not null;
    }

    /// The file that was chosen, until Save makes a copy of it.
    private string? picture;
    /// Tests have their own.
    internal Func<string?> AskForPicture { get; set; }

    private void ChoosePictureClick(object sender, RoutedEventArgs e)
    {
        if (AskForPicture() is not { } file) return;
        picture = file;
        ShowMark();
    }

    private void RemovePictureClick(object sender, RoutedEventArgs e)
    {
        picture = null;
        ShowMark();
        ChoosePicture.Focus();
    }

    private IReadOnlyList<string> Typed => AccountTags.In(TagsBox.Text, filled, model.TagNames);

    private void Fill(IReadOnlyList<string> tags)
    {
        filled = tags;
        TagsBox.Text = string.Join(", ", tags);
        TagsBox.CaretIndex = TagsBox.Text.Length;
        ShowKnown();
    }

    /// It can still be read and copied from.
    private void Lock(bool locked) => (TagsBox.IsReadOnly, Known.IsEnabled) = (locked, !locked);

    /// The list can be from when the tags couldn't be read, and saving what it has would lose the others. So they are read again first.
    private async Task ReadTagsAsync()
    {
        if (isReading) return;
        isReading = true;
        try
        {
            var now = await model.TagsOfAsync(row);
            if (!now.SequenceEqual(saved)) Fill(saved = now);
            Lock(false);
            TagsProblem.Visibility = Visibility.Collapsed;
            ShowKnown();
        }
        catch (Exception e)
        {
            Lock(true);
            var text = OmniGraft.App.Problem.Describe(e, Phrase.Of("Tags can’t be changed now, as they couldn’t be read. Everything else here can be saved."));
            if (TagsProblem.IsVisible && TagsProblem.Text == text) return;
            (TagsProblem.Text, TagsProblem.Visibility) = (text, Visibility.Visible);
            // Nothing can be added, and nothing typed there.
            ShowKnown();
            if (TagsBox.IsKeyboardFocusWithin || FocusManager.GetFocusedElement(this) == TagsBox) NoteBox.Focus();
            UpdateLayout();
            MainWindow.Announce(TagsProblem);
        }
        finally { isReading = false; }
    }

    private void ShowKnown(object sender, RoutedEventArgs e) => ShowKnown();
    private void ShowKnown()
    {
        Known.ItemsSource = model.TagNames.Except(Typed, AccountTags.Same).Take(12).Select(t => new KnownTag(t)).ToList();
        Known.Visibility = Known.HasItems && TagsProblem.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddKnown(object sender, RoutedEventArgs e)
    {
        // Filled anew, so that each stays the tag it is, also one with a comma in it.
        Fill([.. Typed, ((KnownTag)((FrameworkElement)sender).DataContext).Tag]);
        // The button is gone.
        TagsBox.Focus();
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        var tags = Typed;
        // Null leaves them, whatever is in the file.
        var same = TagsBox.IsReadOnly || tags.SequenceEqual(saved);
        Accept.IsEnabled = false;
        var isNote = false;
        var problem = await model.DescribeAsync(row, same ? null : tags.FirstOrDefault() ?? "", NoteBox.Text, ChecksUsage.IsChecked != true, LimitSource.Known((string)SourceChoice.SelectedValue), same ? null : [.. tags.Skip(1)], shown with { Group = saved.FirstOrDefault(), MoreTags = AccountTags.Join(saved.FirstOrDefault(), saved.Skip(1)) },
            // Its note is seen now, so the next time counts. After any other problem nobody saw it.
            now => { shown = shown with { Note = now.Note }; isNote = true; });
        if (problem is null)
        {
            model.ChoosePace(row, int.TryParse(PaceChoice.SelectedValue as string, out var every) ? every : null);
            // What is saved now is no change any more when the marks can't be.
            shown = shown with { Note = row.Account.Note, Paused = row.Account.Paused, ReadFrom = row.Account.ReadFrom };
            if (!same) Fill(saved = row.Account.Tags);
            // Last, as a changed note says that nothing was saved.
            problem = await model.MarkAsync(row, AccountMarks.Initials(InitialsBox.Text) == shown.Initials ? null : InitialsBox.Text, Colour == shown.Colour ? null : Colour ?? "", picture == shown.Picture ? null : picture ?? "") is { } marks ? $"{Phrase.Of("Everything else here is saved.")} {marks}" : null;
        }
        Accept.IsEnabled = true;
        if (problem is null) { Close(); return; }
        Problem.Text = problem;
        Problem.Visibility = Visibility.Visible;
        // Save lost the focus while it was off.
        if (isNote) NoteBox.Focus(); else Accept.Focus();
        UpdateLayout();
        MainWindow.Announce(Problem);
    }
}
