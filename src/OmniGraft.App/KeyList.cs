using System.Windows.Input;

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
    public const string None = "None";

    /// Only those that do something now, or could with a key.
    public static IReadOnlyList<(string Name, IReadOnlyList<KeyLine> Lines)> Of(MainModel model)
    {
        KeyLine Its(KeyAction action) => new(model.Keys.Text(action) is { Length: > 0 } key ? key : None, AppKeys.Does(action)) { Action = action };
        List<(string Name, IReadOnlyList<KeyLine> Lines)> all =
        [
            ("Everywhere in the window",
            [
                Its(KeyAction.Palette),
                Its(KeyAction.Help),
                Its(KeyAction.Names),
                Its(KeyAction.Find),
                Its(KeyAction.Refresh),
                new("Escape", "Clear a search, or close what was opened last"),
                Its(KeyAction.CopyMessage),
                new("Alt", "Show the letters that press buttons together with Alt"),
                new(ZoomKeys.Spelled(model.Keys), "Make everything larger, smaller, or as large as at first"),
            ]),
            ("Pages of the menu", [.. model.Keys.Pages.Select(Its), new("Ctrl+Enter", "Open the page you are at in its own window"), new("Alt+Up, Alt+Down", "Move the page you are at in the menu")]),
            ("Accounts",
            [
                .. model.ShowsList ? [Its(KeyAction.AddAccount)] : Array.Empty<KeyLine>(),
                .. model.Rows.Any(r => r.ShowsMove) ? [new KeyLine("Alt+Up, Alt+Down", "Move an account in your own order")] : Array.Empty<KeyLine>(),
                .. model.ShowsList && model.Rows.Skip(1).Any() ? [new("Ctrl+A", "Choose all accounts in the list"), new("Ctrl+Space, Shift+Space", "Choose the account you are at as well, or all up to it"),
                    new KeyLine("Shift+Up, Shift+Down", "Choose the next account as well")] : Array.Empty<KeyLine>(),
            ]),
        ];
        if (model.ShowConversations) all.AddRange(
        [
            ("Conversations and agents",
            [
                new("Enter", "Open the selected conversation, or go to the window of the selected session"),
                new("Ctrl+Enter", "Open its helpers or its conversation, or send your message"),
            ]),
            ("In an open conversation",
            [
                Its(KeyAction.NextPlace),
                Its(KeyAction.PreviousPlace),
                Its(KeyAction.PreviousMessage),
                Its(KeyAction.NextMessage),
                new("Enter", "Show the whole step, or less of it"),
            ]),
        ]);
        if (model.GoToRings is not null) all.Add(("In the rings at the edge",
        [
            new(model.Keys.Text(KeyAction.Palette) is { Length: > 0 } palette ? $"{palette}, Go to the rings" : None, "Give them the keyboard" + (model.TrayHasRings ? ". Go to the rings is also in the menu of the icon by the clock" : "")) { Id = "Rings" },
            new("Up, Down", "Go to another account and see its limits"),
            new("Page Up, Page Down", "Read on, when its limits don’t fit"),
            new("Enter", "Show the account in OmniGraft"),
            new("Escape", "Go back to where you were"),
        ]));
        List<KeyLine> everywhere = [];
        if (model.OpenKey.Works) everywhere.Add(new(model.OpenKey.Text, "Show OmniGraft, or hide it. You choose it in Settings, Windows and updates"));
        if (model.UsageKey.Works) everywhere.Add(new(model.UsageKey.Text, "Show your usage. You choose it in Settings, Look"));
        if (model.Dictation.Works) everywhere.Add(new($"Hold {model.Dictation.Key}", "Type what you say. You choose it in Settings, Dictation"));
        if (everywhere.Count > 0) all.Add(("In every program", everywhere));
        return [.. all.Where(g => g.Lines.Count > 0)];
    }
}
