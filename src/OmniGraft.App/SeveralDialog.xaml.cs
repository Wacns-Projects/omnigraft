using System.Windows;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A tag that some of the accounts have, and whether it is to be taken away.</summary>
internal sealed class TagToRemove(string tag, int has, int of)
{
    public string Tag => tag;
    public string Count => has == of ? "" : $"  {Phrase.Of($"{has} of {of}")}";
    public string Spoken => Phrase.Of($"Take away the tag {tag}, which {has} of {of} have");
    public bool Goes { get; set; }
}

/// <summary>The colour and the tags of several accounts. What isn't touched stays as each account has it. The answer stands beside the button that opened this.</summary>
internal partial class SeveralDialog : Window
{

    private readonly MainModel model;
    private readonly IReadOnlyList<AccountRow> rows;
    private readonly IReadOnlyList<TagToRemove> theirs;

    /// Whoever opens it asks first while names are hidden, as tags can say whose the accounts are.
    public SeveralDialog(Window? owner, MainModel model, IReadOnlyList<AccountRow> rows)
    {
        (this.model, this.rows) = (model, rows);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = Phrase.Of("Colour and tags");
        Heading.Text = Phrase.Count(rows.Count, $"1 account", $"{Numbers.Count(rows.Count):count} accounts");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(420 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        ColourChoice.ItemsSource = new Choice<string>[] { new("", Phrase.Of("Leave as it is")), new("", Phrase.Of("None", "a colour")) }.Concat(AccountMark.Colours).ToList();
        ColourChoice.SelectedIndex = 0;
        Theirs.ItemsSource = theirs = [.. rows.SelectMany(r => r.Account.Tags).GroupBy(t => t, AccountTags.Same).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => new TagToRemove(g.Key, g.Count(), rows.Count))];
        RemovePart.Visibility = theirs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowKnown();
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && HasChanges;
        Loaded += (_, _) => ColourChoice.Focus();
    }

    private bool HasChanges => TagsBox.Text.Trim().Length > 0 || ColourChoice.SelectedIndex > 0 || theirs.Any(t => t.Goes);
    private IReadOnlyList<string> Typed => AccountTags.In(TagsBox.Text, [], model.TagNames);

    private void ShowKnown(object sender, RoutedEventArgs e) => ShowKnown();
    /// Not those that all of them have already.
    private void ShowKnown()
    {
        if (theirs is null) return;
        Known.ItemsSource = model.TagNames.Except(Typed, AccountTags.Same).Where(t => !rows.All(r => r.Account.Tags.Contains(t, AccountTags.Same))).Take(12).Select(t => new KnownTag(t)).ToList();
        Known.Visibility = Known.HasItems ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddKnown(object sender, RoutedEventArgs e)
    {
        TagsBox.Text = string.Join(", ", Typed.Append(((KnownTag)((FrameworkElement)sender).DataContext).Tag));
        // The button is gone.
        TagsBox.Focus();
        TagsBox.CaretIndex = TagsBox.Text.Length;
    }

    private void AcceptClick(object sender, RoutedEventArgs e)
    {
        var (add, changes) = (Typed, HasChanges);
        // One that is typed as well is meant to be there.
        List<string> remove = [.. theirs.Where(t => t.Goes && !add.Contains(t.Tag, AccountTags.Same)).Select(t => t.Tag)];
        var colour = ColourChoice.SelectedIndex switch { 0 => null, 1 => "", _ => ((Choice<string>)ColourChoice.SelectedItem).Key };
        // Nothing is left to keep.
        TagsBox.Text = "";
        ColourChoice.SelectedIndex = 0;
        foreach (var tag in theirs) tag.Goes = false;
        Close();
        if (changes) _ = model.Several.LabelAsync(rows, add, remove, colour);
    }
}
