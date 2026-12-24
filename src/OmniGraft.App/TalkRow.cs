using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A row of a long list in groups. The heading belongs to the first row of its group, so that the list needs to make only the rows on screen.</summary>
internal abstract class TalkRow : Observable
{
    /// Over the first one of a group, otherwise "".
    public abstract string Heading { get; }
    /// The ends of a group, where its card is rounded off.
    public abstract bool IsFirst { get; }
    public abstract bool IsLast { get; }
    /// What the group is about: its picture beside the heading, and its colour. "" for groups that only sort.
    public virtual string Tone => "";

    internal static string LetterOf(Account account) => account.Name is { Length: > 0 } name && !account.IsDefault
        ? System.Globalization.StringInfo.GetNextTextElement(name).ToUpper(System.Globalization.CultureInfo.CurrentCulture) : "D";
}

/// <summary>Something to do with the chosen conversations. The letter after _ is its key in the menu.</summary>
internal sealed record ChatAction(string Group, string Icon, string Label, Action Do)
{
    internal const string Open = "Open", Arrange = "Arrange", Save = "Copy and save", Delete = "Delete";
    /// In a menu of its own, when there are any.
    public IReadOnlyList<ChatAction> Choices { get; init; } = [];
}
