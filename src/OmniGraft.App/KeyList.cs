using System.Windows.Input;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>What one combination of keys does.</summary>
internal sealed record KeyLine(string Keys, string Does)
{
    /// For one that the person can change. It is listed without a key too.
    public KeyAction? Action { get; init; }
    /// Stays the same while the list is open. Needed when what it does is said in other words after a change.
    public string Id { get; init; } = Does;
}

/// <summary>The keys of OmniGraft. A new one is added here too, and to nothing that Windows, a text box or a screen reader uses. One that can be changed is a KeyAction.</summary>
internal static class KeyList
{
    /// By what the keyboard's layout calls it, as Ctrl+C is, so it is also right where that key types another letter.
    public static Key Of(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        // Something that types Japanese or Chinese, or an accent, has taken it already.
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    };

    /// The original key.
    public const string Names = "Ctrl+Shift+H";
    /// What a line without a key says.
    public static string None => Phrase.Of("None", "a key");

    /// Only those that do something now, or could with a key.
    public static IReadOnlyList<(string Name, IReadOnlyList<KeyLine> Lines)> Of(MainModel model)
    {
        KeyLine Its(KeyAction action) => new(model.Keys.Text(action) is { Length: > 0 } key ? key : None, AppKeys.Does(action)) { Action = action };
        List<(string Name, IReadOnlyList<KeyLine> Lines)> all =
        [
            (Phrase.Of("Everywhere in the window"),
            [
                Its(KeyAction.Palette),
                Its(KeyAction.Help),
                Its(KeyAction.Names),
                Its(KeyAction.Find),
                Its(KeyAction.Refresh),
                new(Phrase.Of("Escape", "a key"), Phrase.Of("Clear a search, or close what was opened last")),
                Its(KeyAction.CopyMessage),
                new(Phrase.Of("Alt", "a key"), Phrase.Of("Show the letters that press buttons together with Alt")),
                new(ZoomKeys.Spelled(model.Keys), Phrase.Of("Make everything larger, smaller, or as large as at first")),
            ]),
            (Phrase.Of("Pages of the menu"), [.. model.Keys.Pages.Select(Its), new(Phrase.Of("Ctrl+Enter"), Phrase.Of("Open the page you are at in its own window")), new(Phrase.Of("Alt+Up, Alt+Down"), Phrase.Of("Move the page you are at in the menu"))]),
            (Phrase.Of("Accounts"),
            [
                .. model.ShowsList ? [Its(KeyAction.AddAccount)] : Array.Empty<KeyLine>(),
                .. model.Rows.Any(r => r.ShowsMove) ? [new KeyLine(Phrase.Of("Alt+Up, Alt+Down"), Phrase.Of("Move an account in your own order"))] : Array.Empty<KeyLine>(),
                .. model.ShowsList && model.Rows.Skip(1).Any() ? [new(Phrase.Of("Ctrl+A"), Phrase.Of("Choose all accounts in the list")), new(Phrase.Of("Ctrl+Space, Shift+Space"), Phrase.Of("Choose the account you are at as well, or all up to it")),
                    new KeyLine(Phrase.Of("Shift+Up, Shift+Down"), Phrase.Of("Choose the next account as well"))] : Array.Empty<KeyLine>(),
            ]),
        ];
        if (model.ShowConversations) all.AddRange(
        [
            (Phrase.Of("Conversations and agents"),
            [
                new(Phrase.Of("Enter", "a key"), Phrase.Of("Open the selected conversation, or go to the window of the selected session")),
                new(Phrase.Of("Ctrl+Enter"), Phrase.Of("Open its helpers or its conversation, or send your message")),
            ]),
            (Phrase.Of("In an open conversation"),
            [
                Its(KeyAction.NextPlace),
                Its(KeyAction.PreviousPlace),
                Its(KeyAction.PreviousMessage),
                Its(KeyAction.NextMessage),
                new(Phrase.Of("Enter", "a key"), Phrase.Of("Show the whole step, or less of it")),
            ]),
        ]);
        if (model.GoToRings is not null) all.Add((Phrase.Of("In the rings at the edge"),
        [
            new(model.Keys.Text(KeyAction.Palette) is { Length: > 0 } palette ? Phrase.Of($"{palette}, Go to the rings") : None, Phrase.Of(model.TrayHasRings ? "Give them the keyboard. Go to the rings is also in the menu of the icon by the clock" : "Give them the keyboard")) { Id = "rings" },
            new(Phrase.Of("Up, Down"), Phrase.Of("Go to another account and see its limits")),
            new(Phrase.Of("Page Up, Page Down"), Phrase.Of("Read on, when its limits don’t fit")),
            new(Phrase.Of("Enter", "a key"), Phrase.Of("Show the account in OmniGraft")),
            new(Phrase.Of("Escape", "a key"), Phrase.Of("Go back to where you were")),
        ]));
        List<KeyLine> everywhere = [];
        if (model.OpenKey.Works) everywhere.Add(new(model.OpenKey.Text, Phrase.Of("Show OmniGraft, or hide it. You choose it in Settings, Windows and updates")));
        if (model.UsageKey.Works) everywhere.Add(new(model.UsageKey.Text, Phrase.Of("Show your usage. You choose it in Settings, Look")));
        if (model.Dictation.Works) everywhere.Add(new(model.Dictation.HandsFree ? model.Dictation.KeyShown : Phrase.Of($"Hold {model.Dictation.KeyShown}"), Phrase.Of("Type what you say. You choose it in Settings, Dictation")));
        if (everywhere.Count > 0) all.Add((Phrase.Of("In every program"), everywhere));
        return [.. all.Where(g => g.Lines.Count > 0)];
    }
}
