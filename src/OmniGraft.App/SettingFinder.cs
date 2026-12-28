using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One line of Settings that can be found. The item is set for a line that is made for each item of a list.</summary>
internal sealed record FoundSetting(SettingCategory Category, string Heading, SettingLine Line, object? Item)
{
    public string Name { get; } = System.Text.RegularExpressions.Regex.Replace(Line.Text, "_(.)", "$1");
    /// For the code, which knows it by its English name.
    public string Key => Line.English ?? Name;
    public string Place => Heading.Length > 0 ? $"{Category.Title} › {Heading}" : Category.Title;
}

/// <summary>Finds settings by words of their names, explanations and choices. It reads the page itself, so a new setting needs nothing here.
/// Words that people would type and that stand nowhere are written at the line, as SettingLine.Words.</summary>
internal static class SettingFinder
{
    /// Every setting there is now. One that the page doesn't show is left out.
    public static IReadOnlyList<FoundSetting> All(IEnumerable<SettingCategory> categories) => [.. categories.SelectMany(c => Lines(c, null).Select(l => new FoundSetting(c, l.Card?.Heading ?? "", l.Line, l.Item)))];

    public static IReadOnlyList<(FoundSetting Setting, string Why, int Rank)> Find(IEnumerable<SettingCategory> categories, string text)
    {
        var typed = TypedWords.Of(text);
        if (typed.Count == 0) return [];
        var found = new List<(FoundSetting Setting, string Why, int Rank)>();
        SettingCard? last = null;
        foreach (var (category, card, line, item) in categories.SelectMany(c => Lines(c, null).Select(l => (c, l.Card, l.Line, l.Item))))
        {
            var setting = new FoundSetting(category, card?.Heading ?? "", line, item);
            var (choices, buttons) = Inside(line);
            // What a card says about all of its lines would else bring each of them.
            var note = card is not null && card != last ? card.Note : "";
            last = card;
            if (TypedWords.Rank(typed, setting.Name, setting.Heading, line.Words, string.Join(' ', choices), line.Note + " " + line.Info + " " + string.Join(' ', buttons), category.Title, note) is not { } rank) continue;
            found.Add((setting, Why(typed, setting, line, choices, buttons, note), rank));
        }
        return [.. found.OrderBy(f => f.Rank)];
    }

    /// The choice, the button or the explanation that has a word, when it isn't in what is shown anyway. At last the other word itself.
    private static string Why(IReadOnlyList<string> typed, FoundSetting setting, SettingLine line, IReadOnlyList<string> choices, IReadOnlyList<string> buttons, string cardNote)
    {
        foreach (var word in typed)
        {
            if (TypedWords.With(word, [setting.Name, setting.Place]) is not null) continue;
            if (TypedWords.With(word, choices) is { } choice) return Phrase.Of($"With the choice “{choice}”");
            // A note can be long, and only one of its sentences is the reason.
            if (TypedWords.With(word, new[] { line.Note, line.Info, cardNote }.SelectMany(n => System.Text.RegularExpressions.Regex.Split(n, @"(?<=[.!?])\s+"))) is { } sentence) return sentence;
            if (TypedWords.With(word, buttons) is { } button) return Phrase.Of($"With the button “{button}”");
            if (TypedWords.With(word, line.Words.Split(' ')) is { } other) return Other(other);
        }
        return "";
    }

    /// For a word that stands nowhere on screen.
    public static string Other(string word) => Phrase.Of($"Has to do with “{word}”");

    private static IEnumerable<(SettingCard? Card, SettingLine Line, object? Item)> Lines(DependencyObject part, SettingCard? card)
    {
        if (part is ItemsControl { ItemTemplate: { } template, ItemsSource: { } items })
        {
            // Those lines are only made while they are on screen. One made here for each item says the same,
            // but its bindings only work later, so the item gives its name.
            foreach (var item in items)
            {
                if (template.LoadContent() is not SettingLine line) yield break;
                line.Text = item.ToString() ?? "";
                yield return (card, line, item);
            }
            yield break;
        }
        foreach (var child in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>())
        {
            // Not IsVisible: that is false for all categories but one.
            if (child is SettingCategory or not UIElement { Visibility: not Visibility.Visible })
            {
                if (child is SettingLine line) yield return (card, line, null);
                else foreach (var inner in Lines(child, child as SettingCard ?? card)) yield return inner;
            }
        }
    }

    /// The choices of its lists, and the names of its buttons.
    private static (IReadOnlyList<string> Choices, IReadOnlyList<string> Buttons) Inside(SettingLine line)
    {
        var (choices, buttons) = (new List<string>(), new List<string>());
        void Look(DependencyObject part)
        {
            if (part is ComboBoxItem { Content: string choice }) { choices.Add(choice); return; }
            if (part is ComboBox { ItemsSource: { } items } list) choices.AddRange(items.Cast<object>().Select(i => Shown(i, list.DisplayMemberPath)));
            // One without words has a name for a screen reader, and some have both.
            if (part is Button button) buttons.AddRange(new[] { button.Content as string ?? "", AutomationProperties.GetName(button) }.Where(n => n.Length > 0).Select(n => n.Replace("_", "")));
            foreach (var child in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>()) Look(child);
        }
        Look(line);
        return (choices, buttons);
    }

    /// As the list shows it. Those that are made only when it is opened aren't there yet.
    private static string Shown(object item, string path) => (path.Length > 0 ? System.ComponentModel.TypeDescriptor.GetProperties(item)[path]?.GetValue(item) : item)?.ToString() ?? "";
}
