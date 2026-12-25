using System.Windows.Input;

namespace OmniGraft.App;

/// <summary>What one combination of keys does.</summary>
internal sealed record KeyLine(string Keys, string Does);

/// <summary>The keys of OmniGraft. A new one is added here too, and to nothing that Windows, a text box or a screen reader uses.</summary>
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

    public const string Names = "Ctrl+Shift+H";
    public static bool IsForNames(KeyEventArgs e) => Of(e) == Key.H && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift);

    /// Only those that do something now.
    public static IReadOnlyList<(string Name, IReadOnlyList<KeyLine> Lines)> Of(MainModel model)
    {
        List<(string Name, IReadOnlyList<KeyLine> Lines)> all =
        [
            ("Everywhere in the window",
            [
                new("Ctrl+K", "Go somewhere or do something by typing it"),
                new($"Ctrl+1 to Ctrl+{(model.ShowConversations ? 6 : 4)}", "Open a page of the menu, counted from the top"),
                .. model.UsageKey.Works && model.UsageKey.Text == Names ? Array.Empty<KeyLine>() : [new KeyLine(Names, "Hide names and emails, or show them again")],
                new("Ctrl+F", "Search, on a page that has a search"),
                new("F5", "Refresh, on a page that can be refreshed"),
                new("Escape", "Clear a search, or close what was opened last"),
                new("Ctrl+Shift+C", "Copy the newest message, and pressed again the next one"),
                new("Alt", "Show the letters that press buttons together with Alt"),
            ]),
            ("Accounts",
            [
                .. model.ShowsList ? [new KeyLine("Ctrl+N", "Add an account")] : Array.Empty<KeyLine>(),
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
                new("F3, Shift+F3", "Go to the next or the previous place with the words"),
                new("Ctrl+Up, Ctrl+Down", "Go to the previous or the next message of yours"),
                new("Enter", "Show the whole step, or less of it"),
            ]),
        ]);
        if (model.GoToRings is not null) all.Add(("In the rings at the edge",
        [
            new("Ctrl+K, Go to the rings", "Give them the keyboard. It is in the menu of the icon by the clock too"),
            new("Up, Down", "Go to another account and see its limits"),
            new("Page Up, Page Down", "Read on, when its limits don’t fit"),
            new("Enter", "Show the account in OmniGraft"),
            new("Escape", "Go back to where you were"),
        ]));
        List<KeyLine> everywhere = [];
        if (model.UsageKey.Works) everywhere.Add(new(model.UsageKey.Text, "Show your usage. You choose it in Settings, Look"));
        if (model.Dictation.Works) everywhere.Add(new($"Hold {model.Dictation.Key}", "Type what you say. You choose it in Settings, Dictation"));
        if (everywhere.Count > 0) all.Add(("In every program", everywhere));
        return [.. all.Where(g => g.Lines.Count > 0)];
    }
}
