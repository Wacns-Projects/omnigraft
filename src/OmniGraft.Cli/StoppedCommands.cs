using OmniGraft.Core;

/// <summary>Sessions that stopped in the middle of their work, for the terminal. It only lists them: each goes on with omnigraft resume in its folder.</summary>
internal static class StoppedCommands
{
    public const string Usage = "omnigraft stopped [--json]";

    private static string Plain(string text) => text.Replace('’', '\'').Replace('“', '"').Replace('”', '"');
    private static string Name(StopKind kind) => kind == StopKind.AtLimit ? "limit" : "cut-off";

    public static IEnumerable<object> Listed(IReadOnlyList<StoppedSession> stopped, DateTimeOffset now) => stopped.Select(s => new
    {
        app = Providers.Key(s.Chat.Home.Provider), name = s.Chat.Home.Name, id = s.Chat.Id, stopped = Name(s.Kind), since = s.At, title = s.Chat.Title, folder = s.Chat.Folder,
        canContinue = s.WhyNot.Length == 0, whyNot = Plain(s.WhyNot), continueIn = s.Folder, startsLater = Plain(s.Later), cachedUntil = s.Cache is { } cache && cache.IsKept(now) ? cache.Until : (DateTimeOffset?)null,
    });

    public static IEnumerable<string> List(IReadOnlyList<StoppedSession> stopped)
    {
        if (stopped.Count == 0) return ["No session of the last 7 days is known to have stopped in the middle of its work. Antigravity isn't looked at."];
        return
        [
            .. Table.Lines(["APP", "NAME", "STOPPED", "SINCE", "ID", "FOLDER", "CAN BE CONTINUED"], stopped.Select(s => new[]
            {
                Providers.Label(s.Chat.Home.Provider), s.Chat.Home.Name, s.Kind == StopKind.AtLimit ? "at a limit" : "cut off at work", s.At.ToLocalTime().ToString("g"), s.Chat.Id, s.Chat.Folder.Length > 0 ? s.Chat.Folder : "-",
                s.WhyNot.Length > 0 ? $"no: {Plain(s.WhyNot)}" : string.Join(" ", new[] { s.MovedTo.Length > 0 ? $"yes, in {s.MovedTo}, as its own folder is gone." : "yes", Plain(s.Later) }.Where(t => t.Length > 0)),
            })),
            "To continue one, go to its folder, or to the one named beside it, and run: omnigraft resume <app> <name> <id>",
        ];
    }
}
